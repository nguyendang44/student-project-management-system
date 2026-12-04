import type { WordAutomaticSelection, WordComparisonResult, WordReportClaim, WordFunctionSelection, WordFunctionInput } from './gitProgress.api'

export const WORD_FILE_BYTES = 10 * 1024 * 1024
export const WORD_MAX_CLAIMS = 200
export const WORD_CLAIM_CHARACTERS = 2000
export const WORD_BATCH_SIZE = 4

export function validateAutomaticWordSelection(value: WordAutomaticSelection): WordAutomaticSelection {
  const source = value?.document?.items
  if (!Array.isArray(source) || !Array.isArray(value.claims) || !source.length ||
    value.readItems !== source.length || value.workItems !== value.claims.length ||
    value.readItems !== value.workItems + value.planItems + value.contextItems ||
    value.workItems !== source.filter(i => i.kind === 'work').length ||
    value.planItems !== source.filter(i => i.kind === 'plan').length ||
    value.contextItems !== source.filter(i => i.kind === 'context').length ||
    value.claims.length < 1 || value.claims.length > WORD_MAX_CLAIMS ||
    new Set(source.map(i => i.id)).size !== source.length ||
    new Set(value.claims.map(c => c.id)).size !== value.claims.length ||
    value.claims.some(c => !source.some(i => i.id === c.id && i.kind === 'work' && i.text === c.text) ||
      !c.text.trim() || c.text.length > WORD_CLAIM_CHARACTERS))
    throw new Error('AI chưa trả đủ nội dung Word hợp lệ. Chưa tính tỷ lệ đối chiếu.')
  return value
}

export async function compareWordInBatches(claims: WordReportClaim[],
  compare: (batch: WordReportClaim[], signal: AbortSignal) => Promise<WordComparisonResult>,
  signal: AbortSignal, progress: (completed: number) => void): Promise<WordComparisonResult> {
  if (!claims.length || claims.length > WORD_MAX_CLAIMS || new Set(claims.map(c => c.id)).size !== claims.length ||
      claims.some(c => !c.text.trim() || c.text.length > WORD_CLAIM_CHARACTERS))
    throw new Error(`Chọn 1–${WORD_MAX_CLAIMS} mục, mỗi mục tối đa ${WORD_CLAIM_CHARACTERS} ký tự.`)
  const items: WordComparisonResult['items'] = [], proofs: string[] = []
  progress(0)
  for (let start = 0; start < claims.length; start += WORD_BATCH_SIZE) {
    signal.throwIfAborted()
    const batch = claims.slice(start, start + WORD_BATCH_SIZE).map(c => ({ ...c, text: c.text.trim() }))
    const response = await compare(batch, signal)
    signal.throwIfAborted()
    const expected = new Map(batch.map(c => [c.id, c]))
    if (!response || !Array.isArray(response.items) || response.items.length !== batch.length ||
      new Set(response.items.map(row => row.id)).size !== batch.length || response.items.some(row => {
        const claim = expected.get(row.id)
        return !claim || row.claim !== claim.text || !['full', 'partial', 'missing'].includes(row.status) ||
          !Array.isArray(row.evidence) || row.status !== 'missing' && !row.evidence.length
      })) throw new Error('Lượt đối chiếu chưa trả đủ kết quả hợp lệ. Chưa tính tỷ lệ mới.')
    items.push(...response.items.map(row => ({ ...row, section: expected.get(row.id)?.section, location: expected.get(row.id)?.location })))
    progress(items.length)
  }
  const full = items.filter(item => item.status === 'full').length
  const partial = items.filter(item => item.status === 'partial').length
  return { score: Math.round((full + partial * .5) * 1000 / items.length) / 10,
    full, partial, missing: items.length - full - partial, items }
}

export function validateWordFunctions(value: WordFunctionSelection): WordFunctionSelection {
  const items = value?.document?.items
  const fail = () => { throw new Error('AI chưa tổng hợp đủ chức năng từ Word. Chưa tính tỷ lệ mới.') }
  if (!Array.isArray(items) || !Array.isArray(value.functions) || !items.length ||
      value.readItems !== items.length || value.readItems !== value.workItems + value.planItems + value.contextItems ||
      value.workItems !== items.filter(i => i.kind === 'work').length ||
      value.planItems !== items.filter(i => i.kind === 'plan').length ||
      value.contextItems !== items.filter(i => i.kind === 'context').length ||
      !value.functions.length || value.functions.length > WORD_MAX_CLAIMS || new Set(items.map(i => i.id)).size !== items.length) return fail()
  const source = new Map(items.filter(i => i.kind !== 'plan').map(i => [i.id, i]))
  const seen = new Set<number>(), ids = new Set<number>()
  for (const f of value.functions) {
    if (!Number.isInteger(f.id) || f.id <= 0 || ids.has(f.id) || !f.title?.trim() || f.title.length > 120 ||
        !Array.isArray(f.sourceIds) || !f.sourceIds.length) return fail()
    ids.add(f.id)
    for (const id of f.sourceIds) {
      const item = source.get(id)
      if (!item || seen.has(id) || !item.text.trim() || item.text.length > WORD_CLAIM_CHARACTERS) return fail()
      seen.add(id)
    }
  }
  if (items.some(i => i.kind === 'work' && !seen.has(i.id)) || seen.size > WORD_MAX_CLAIMS) return fail()
  return value
}

export async function compareFunctions(selection: WordFunctionSelection,
  compare: (functions: WordFunctionInput[], signal: AbortSignal) => Promise<WordComparisonResult>,
  signal: AbortSignal, progress: (count: number) => void): Promise<WordComparisonResult> {
  validateWordFunctions(selection)
  const source = new Map(selection.document.items.map(i => [i.id, i]))
  const items: WordComparisonResult['items'] = [], proofs: string[] = []
  progress(0)
  for (const f of selection.functions) {
    signal.throwIfAborted()
    const claims = f.sourceIds.map(id => { const i = source.get(id)!; return { id, text: i.text, section: i.section, location: i.location } })
    const result = await compare([{ id: f.id, title: f.title, kind: f.kind, claims }], signal)
    signal.throwIfAborted()
    const row = result?.items?.[0]
    if (result?.items?.length !== 1 || row?.id !== f.id || row.claim !== f.title ||
        !['full', 'partial', 'missing'].includes(row.status) || !Array.isArray(row.evidence) || row.status !== 'missing' && !row.evidence.length)
      throw new Error('Ollama chưa trả đủ kết quả chức năng hợp lệ. Chưa tính tỷ lệ mới.')
    const coverage = row.coveragePercent
    if (row.assessmentMode !== 'whole-function' || typeof coverage !== 'number' || !Number.isFinite(coverage) || coverage < 0 || coverage > 100 ||
        !row.reason?.trim() || row.status !== (coverage > 80 ? 'full' : coverage > 0 ? 'partial' : 'missing') ||
        !Array.isArray(row.supportedAspects) || !Array.isArray(row.missingAspects) ||
        row.supportedAspects.some(s => typeof s !== 'string' || !s.trim()) || row.missingAspects.some(s => typeof s !== 'string' || !s.trim()) ||
        coverage > 0 && !row.supportedAspects.length || coverage === 0 && (row.supportedAspects.length > 0 || row.evidence.length > 0) ||
        coverage < 100 && !row.missingAspects.length || row.details?.length)
      throw new Error('Kết quả chưa đánh giá toàn chức năng hoặc thiếu giải thích/bằng chứng. Chưa tính tỷ lệ mới; kiểm tra đã cập nhật backend.')
    items.push(row); if (result.proof) proofs.push(result.proof); progress(items.length)
  }
  const full = items.filter(i => i.status === 'full').length, partial = items.filter(i => i.status === 'partial').length
  return { items, full, partial, missing: items.length - full - partial, proofs,
    score: Math.round((full + partial * .5) * 1000 / items.length) / 10 }
}
