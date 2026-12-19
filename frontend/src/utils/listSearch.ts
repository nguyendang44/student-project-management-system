export function normalizeSearch(value: string) {
  return value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[đĐ]/g, 'd').toLowerCase().trim()
}
const statusNames: Record<string, string> = {
  IN_PROGRESS: 'đang thực hiện', NOT_STARTED: 'chưa bắt đầu', COMPLETED: 'hoàn thành đã duyệt',
  APPROVED: 'đã duyệt', PENDING: 'đang chờ', ACCEPTED: 'đã chấp nhận', REJECTED: 'từ chối',
  CANCELLED: 'đã hủy', OFFERED: 'giảng viên đã đồng ý', REVISION_REQUIRED: 'cần chỉnh sửa',
  AVAILABLE: 'còn chỗ', FULL: 'hết chỗ', PUBLISHED: 'đã công bố', DRAFT: 'bản nháp',
}
function text(value: unknown): string {
  if (value == null) return ''
  if (Array.isArray(value)) return value.map(text).join(' ')
  if (typeof value === 'object') return Object.entries(value).filter(([key]) => !/password|token|secret/i.test(key)).map(([, v]) => text(v)).join(' ')
  const raw = String(value)
  const date = /^(\d{4})-(\d{2})-(\d{2})/.exec(raw)
  return raw + ' ' + (statusNames[raw] || '') + (date ? ` ${date[3]}/${date[2]}/${date[1]}` : '')
}
export function matchesListSearch(value: unknown, query: string) {
  const terms = normalizeSearch(query).split(/\s+/).filter(Boolean)
  if (!terms.length) return true
  const haystack = normalizeSearch(text(value))
  return terms.every(term => haystack.includes(term))
}
