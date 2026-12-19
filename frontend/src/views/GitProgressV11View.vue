<script setup lang="ts">
import { incompleteGit, INCOMPLETE_GIT_MESSAGE, COMPLETE_FILTERED_SCOPE_MESSAGE, safeDiffReadComplete } from '../features/gitProgress/gitProgress.coverage'
import ListSearch from '../components/ListSearch.vue'
import { useListSearch } from '../composables/useListSearch'
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import GitProgressStages from '../components/GitProgressStages.vue'
import { runLabel } from '../features/gitProgress/gitProgress.presentation'
import GitProgressSchedules from '../components/GitProgressSchedules.vue'
import GitProgressVerificationPanel from '../components/GitProgressVerificationPanel.vue'
import GitProgressVerificationFilter from '../components/GitProgressVerificationFilter.vue'
import { isReview, matchesVerification, verificationOf, verificationCounts, type VerificationFilter } from '../features/gitProgress/gitProgress.verification'

import { HttpError } from '../api/client'
import { useAuthStore } from '../stores/auth'
import { projectProgressApi, type ProjectV07 } from '../features/progress/projectProgress.api'
import { githubApi } from '../features/github/github.api'
import type { GithubRepositoryLink, GithubCommit } from '../features/github/github.types'
import { latestTwentyValidCommits, isCommitOrderValid, formatCommitChoice } from '../features/gitProgress/gitProgress.commitSelection'
import { gitProgressApi, type GitProgressRun, type GitProgressRunListItem,
  type GitProgressFile, type GitProgressEvidence, type GitProgressAiDiagnostics } from '../features/gitProgress/gitProgress.api'

const route = useRoute()
const auth = useAuthStore()
const projects = ref<ProjectV07[]>([])
const projectId = ref('')
const repos = ref<GithubRepositoryLink[]>([])
const repositoryId = ref('')
const commits = ref<GithubCommit[]>([])
const manualShaMode = ref(false)
const baseSha = ref('')
const headSha = ref('')
const runs = ref<GitProgressRunListItem[]>([])
const active = ref<GitProgressRun | null>(null)
const busy = ref(false)
const loading = ref(false)
const error = ref('')
const info = ref('')
const deletingId = ref('')
const historyQuery = ref('')
const historyRuns = computed(() => {
  const query = historyQuery.value.trim().toLowerCase().replace(/\s+/g, '')
  return runs.value.filter(run => !query || `${run.baseSha}→${run.headSha}`.toLowerCase().includes(query))
})
const viewedDifferentPair = computed(() => !!active.value &&
  (active.value.baseSha.toLowerCase() !== baseSha.value.toLowerCase() || active.value.headSha.toLowerCase() !== headSha.value.toLowerCase()))
const fetchedAt = ref<string | null>(null)
const viewing = ref(false)
const clock = ref(Date.now())
let clockTimer: ReturnType<typeof setInterval> | undefined
let disposed = false, scopeVersion = 0, viewVersion = 0, actionVersion = 0
const elapsed = computed(() => {
  if (!active.value || !['PENDING', 'RUNNING'].includes(active.value.status)) return ''
  const seconds = Math.max(0, Math.floor((clock.value - new Date(active.value.createdAt).getTime()) / 1000))
  return `${Math.floor(seconds / 60)} phút ${seconds % 60} giây`
})
function commitMeta(sha: string) {
  const commit = commits.value.find(row => row.sha === sha)
  return commit ? `${commit.author || 'Chưa rõ tác giả'} · ${fmt(commit.committedAt)}` : ''
}
function sameScope(version: number, repo: string) { return !disposed && version === scopeVersion && repositoryId.value === repo }
function acceptReport(report: GitProgressRun) { active.value = report; fetchedAt.value = new Date().toISOString() }

let timer: ReturnType<typeof setTimeout> | undefined
const canRun = computed(() => auth.role === 'Lecturer' || auth.role === 'Admin')
async function refreshScheduledHistory(repoId: string) {
  if (repoId !== repositoryId.value) return
  const version = scopeVersion
  try { const rows = await gitProgressApi.list(repoId); if (sameScope(version, repoId)) runs.value = rows } catch { /* The schedule panel reports its status separately. */ }
}
const shaOkay = (sha: string) => /^[0-9a-f]{40}$/i.test(sha)
// GitHub returns commits newest first. When selecting inside the list, Base
// must precede Head. The backend separately verifies real ancestry/merges.
const commitOrderOkay = computed(() => manualShaMode.value ||
  isCommitOrderValid(commits.value, baseSha.value, headSha.value))
const ready = computed(() => !!repositoryId.value && canRun.value && shaOkay(baseSha.value) &&
  shaOkay(headSha.value) && baseSha.value.toLowerCase() !== headSha.value.toLowerCase() &&
  commitOrderOkay.value)
const selected = computed(() => repos.value.find(r => r.id === repositoryId.value))
const files = computed<GitProgressFile[]>(() => parseArray<GitProgressFile>(active.value?.filesJson))
const evidence = computed<GitProgressEvidence[]>(() => parseArray<GitProgressEvidence>(active.value?.evidenceJson))
const aiDiagnostics = computed<GitProgressAiDiagnostics | null>(() => active.value?.aiDiagnostics ?? null)
const aiIncomplete = computed(() => incompleteGit(active.value))
const completeFilteredScope = computed(() => active.value?.status === 'COMPLETED' && !aiIncomplete.value && (aiDiagnostics.value?.skippedLines ?? 0) > 0)
const diffReadComplete = computed(() => safeDiffReadComplete(aiDiagnostics.value))
const groupingOnlyIncomplete = computed(() => diffReadComplete.value && !aiDiagnostics.value?.gitSourcePartialCoverage &&
  !(aiDiagnostics.value?.featureEvidenceOmitted ?? 0) && ['error', 'grouping-incomplete'].includes(aiDiagnostics.value?.featureReportStatus ?? ''))
const groupingFailureMessage = computed(() => {
  const grouped = aiDiagnostics.value?.grouping
  if (!grouped?.failureReason) return ''
  const reasons: Record<string, string> = {
    'unknown-id': 'AI chọn mã nhóm không tồn tại hoặc chọn chính nhóm đang xét.',
    'duplicate-id': 'AI chọn lặp mã nhóm.',
    'missing-id': 'Kết quả ghép cũ bỏ sót một nhóm.',
    'different-objectives': 'Các nhóm được chọn có thao tác hoặc đối tượng khác nhau.',
    'changed-objective': 'Tên nhóm ghép làm thay đổi thao tác hoặc đối tượng.',
    'duplicate-name': 'Kết quả ghép tạo tên nhóm bị trùng.',
    'invalid-label': 'Tên hoặc mô tả nhóm không đạt yêu cầu.',
    'unsafe-label': 'Tên hoặc mô tả có nội dung không được phép dùng làm kết luận.',
    'unsupported-label': 'Tên hoặc mô tả chưa được bằng chứng hỗ trợ.',
    'verification-rejected': 'Nhóm ghép chưa đạt kiểm tra bằng chứng.',
    'invalid-selection-shape': 'AI chưa trả đúng danh sách nhóm cùng mục tiêu.',
    'invalid-id-type': 'Mã nhóm AI chọn không đúng định dạng.',
  }
  return (grouped.failureDetail && reasons[grouped.failureDetail]) ||
    (grouped.failureReason === 'invalid-assignment' ? 'Cách ghép chưa đạt kiểm tra; các nhóm trước đó vẫn được giữ.' :
      grouped.failureReason === 'invalid-response' ? 'Phản hồi AI sai cấu trúc hoặc chưa hoàn tất.' : 'Lượt gọi AI chưa hoàn tất; kiểm tra Ollama rồi tiếp tục.')
})
const groupingPendingMessage = 'Đã đọc hết các đoạn diff được phép gửi. Bước gom chức năng chưa hoàn tất; tiếp tục để xử lý các cụm còn lỗi và giữ lại các cụm đã đạt.'
const aiUnavailable = computed(() => aiIncomplete.value || (!!aiDiagnostics.value?.analysisStatus && aiDiagnostics.value.analysisStatus !== 'available') ||
  aiDiagnostics.value?.featureReportStatus === 'error')
const rejectionLabels: { key: keyof GitProgressAiDiagnostics['rejections']; label: string }[] = [
  { key: 'unknownId', label: 'Mã bằng chứng AI không tồn tại' },
  { key: 'unsentFile', label: 'File không có trong dữ liệu gửi AI' },
  { key: 'unsentLine', label: 'Dòng mã không khớp diff đã gửi' },
  { key: 'nonFunctionalLine', label: 'Dòng mã không mô tả hành vi' },
  { key: 'testSetupOnly', label: 'Chỉ chuẩn bị dữ liệu kiểm thử' },
  { key: 'groupedTestDetail', label: 'Đã gộp vào nhóm kiểm thử hành vi' },
  { key: 'groupedFeatureDetail', label: 'Bằng chứng đã nằm trong nhóm công việc chính' },
  { key: 'selectionLimit', label: 'Không được chọn do giới hạn số lượng theo file/nhóm' },
  { key: 'invalidLength', label: 'Mô tả quá ngắn hoặc quá dài' },
  { key: 'unsupportedClaim', label: 'Kết luận thiếu bằng chứng' },
  { key: 'semanticMismatch', label: 'Mô tả không được dòng code trích dẫn chứng minh' },
  { key: 'supportingDetail', label: 'Dòng phụ trợ (import/biến test/metadata), không tính công việc riêng' },
  { key: 'boilerplate', label: 'Mô tả chung chung hoặc lặp ý' },
  { key: 'missingAction', label: 'Thiếu hành động cụ thể' },
  { key: 'duplicate', label: 'Nhận xét trùng lặp' },
]
const rejectionRows = computed(() => rejectionLabels
  .map(x => ({ label: x.label, value: aiDiagnostics.value?.rejections?.[x.key] ?? 0 }))
  .filter(x => x.value > 0))
const aiDiagnosticSummary = computed(() => {
  const d = aiDiagnostics.value
  if (!d) return 'Báo cáo cũ chưa lưu dữ liệu chẩn đoán. Hãy tạo báo cáo mới để xem phần tổng hợp chức năng.'
  if (d.analysisStatus === 'timeout') return 'Ollama quá thời gian chờ. Dữ kiện Git vẫn được giữ; bật Ollama rồi phân tích lại cùng cặp commit.'
  if (d.analysisStatus === 'connection-error') return 'Không kết nối được Ollama. Dữ kiện Git vẫn được giữ; kiểm tra Ollama rồi phân tích lại.'
  if (d.analysisStatus === 'invalid-response') return 'Ollama trả phản hồi lỗi hoặc sai cấu trúc. Dữ kiện Git vẫn được giữ; có thể phân tích lại.'
  if (groupingOnlyIncomplete.value) return groupingPendingMessage
  if (aiIncomplete.value) return INCOMPLETE_GIT_MESSAGE
  if (d.sentFiles === 0) return 'Không có đoạn diff phù hợp được gửi cho Ollama.'
  if (evidence.value.some(x => x.source === 'diff-work-report'))
    return 'Báo cáo gom các thao tác GitHub liên quan thành mục công việc theo bằng chứng Git. Xem mức xác minh riêng của từng nhóm.'
  if (evidence.value.some(x => x.source === 'diff-feature-report'))
    return 'Các nhóm AI chỉ chứng minh tuyến API hoặc chưa đủ căn cứ. Báo cáo hiển thị từng thao tác API có bằng chứng từ Git diff; không phải danh sách chức năng đã hoàn thành.'
  if (d.featureReportStatus === 'accepted') return `AI đã tổng hợp ${workItems.value.length} nhóm công việc đang hiển thị từ các dòng thay đổi có bằng chứng.`
  if (d.featureReportStatus === 'empty') return 'AI chưa tìm thấy đủ bằng chứng để xác định chức năng riêng biệt; không có nghĩa sinh viên không làm việc.'
  if (d.featureReportStatus === 'filtered') return 'AI có trả nhóm chức năng nhưng chưa nhóm nào vượt qua kiểm tra bằng chứng. Các thay đổi Git vẫn được lưu.'
  if (d.featureReportStatus === 'error') return 'Không tạo được báo cáo chức năng từ Ollama; hệ thống giữ báo cáo bằng chứng Git dự phòng.'
  if (d.modelItems === 0) return 'Ollama không trả nhận xét chi tiết; các file vẫn có thể đã được đọc hết.'
  return 'AI đã đọc diff; chưa có báo cáo chức năng được xác minh.'
})
const explanationDiagnosticSummary = computed(() => {
  const d = aiDiagnostics.value
  if (!d) return ''
  if (evidence.value.some(x => x.source === 'diff-work-report'))
    return 'Báo cáo gom các thao tác GitHub liên quan thành mục công việc theo bằng chứng Git. Xem mức xác minh riêng của từng nhóm.'
  if (evidence.value.some(x => x.source === 'diff-feature-report'))
    return `Ollama có ${d.featureReportAccepted ?? 0} nhóm đạt bộ lọc gốc; báo cáo sử dụng các thao tác API đối chiếu trực tiếp từ Git để tránh gộp hoặc đặt tên sai.`
  if (d.featureReportStatus === 'accepted') return `Đã giữ ${workItems.value.length} nhóm công việc có các bước và trích dẫn Git.`
  if (d.featureReportStatus === 'empty') return 'Không có nhóm chức năng đủ bằng chứng để lập báo cáo.'
  if (d.featureReportStatus === 'filtered') return 'Các nhóm AI trả về bị loại vì thiếu trích dẫn hợp lệ hoặc mô tả vượt quá bằng chứng.'
  if (d.featureReportStatus === 'error') return 'Lượt tổng hợp chức năng bị lỗi; dữ kiện Git không bị xóa.'
  return 'Chưa có dữ liệu tổng hợp chức năng.'
})
// New reports use one card per user-visible feature; old report shapes remain readable.
type DisplayWork = { item: GitProgressEvidence; explanation: string | null }
const aiFeatureItems = computed(() => evidence.value.filter(x =>
  ['ai-feature-report', 'diff-feature-report', 'diff-work-report'].includes(x.source || '') && !isReview(x)))
const hasDiffFeatureFallback = computed(() => aiFeatureItems.value.some(x => x.source === 'diff-feature-report'))
const hasDiffWorkReport = computed(() => aiFeatureItems.value.some(x => x.source === 'diff-work-report'))
const hasAiFeatureReport = computed(() => aiFeatureItems.value.length > 0)
const workItems = computed<DisplayWork[]>(() => {
  if (aiFeatureItems.value.length > 0)
    return aiFeatureItems.value.map(item => ({ item, explanation: null }))
  const rows = evidence.value.filter(x => !isReview(x))
  const oldExplainers = rows.filter(x => x.source === 'ollama-feature')
  const featureFacts = rows.filter(x => x.source === 'feature-rule')
  const primary = featureFacts.length > 0 ? featureFacts : rows.filter(x => x.source !== 'ollama-feature')
  return primary.map(item => {
    let explanation = item.aiExplanation?.trim() || null
    if (!explanation && item.source === 'feature-rule') {
      const related = oldExplainers.find(x =>
        x.area === item.area && x.file === item.file &&
        x.title === `AI diễn giải: ${item.title || ''}`)
      explanation = related?.description?.trim() || null
    }
    return { item, explanation }
  })
})
const verificationFilter = ref<VerificationFilter>('all')
watch(() => active.value?.id, () => { verificationFilter.value = 'all' })
const reviewItems = computed(() => evidence.value.filter(isReview))
const verificationTotals = computed(() => verificationCounts([...workItems.value.map(x => x.item), ...reviewItems.value]))
const filteredReviews = computed(() => reviewItems.value.filter(item => matchesVerification(item, verificationFilter.value) && listMatches(item)))
const evidenceGroups = computed(() => {
  const groups = new Map<string, DisplayWork[]>()
  for (const row of workItems.value.filter(row => matchesVerification(row.item, verificationFilter.value) && listMatches(row.item))) {
    const area = row.item.area || areaFromPath(row.item.file)
    if (!groups.has(area)) groups.set(area, [])
    groups.get(area)!.push(row)
  }
  const order = ['API', 'AI/Backend', 'Frontend', 'Kiểm thử', 'CSDL', 'Backend khác']
  return Array.from(groups, ([area, items]) => ({ area, items }))
    .sort((a, b) => {
      const x = order.indexOf(a.area), y = order.indexOf(b.area)
      return (x < 0 ? 99 : x) - (y < 0 ? 99 : y)
    })
})
const groupedFeatureCount = computed(() => hasAiFeatureReport.value
  ? aiFeatureItems.value.length : workItems.value.filter(x => x.item.source === 'feature-rule').length)
const supplemental = computed(() => groupedFeatureCount.value > 0
  ? evidence.value.filter(x => !['feature-rule', 'ollama-feature', 'ai-feature-report', 'diff-feature-report', 'diff-work-report', 'verification-review'].includes(x.source || '') && !isReview(x)) : [])
// This label is deterministic from path/type. It is NOT an AI judgment
// about completion, passing tests, or functionality running in production.
function supplementalKind(row: GitProgressEvidence): string {
  const path = row.file
  if (/IntegrationTests\/|\/tests\/|\.spec\.ts$/i.test(path)) return 'Mã kiểm thử'
  if (/^scripts\/|\.(?:sql|tf|json|yml|yaml|csproj)$/i.test(path)) return 'Script / cấu hình'
  if (/^frontend\//i.test(path)) return 'Tích hợp giao diện'
  if (/\/Endpoints\/|\/Program\.cs$/i.test(path)) return 'Khai báo API / cấu hình dịch vụ'
  if (/\/Services\//i.test(path)) return 'Mã xử lý backend'
  return 'Chi tiết kỹ thuật'
}
const supplementalGroups = computed(() => {
  const groups = new Map<string, GitProgressEvidence[]>()
  for (const item of supplemental.value) {
    const label = supplementalKind(item)
    if (!groups.has(label)) groups.set(label, [])
    groups.get(label)!.push(item)
  }
  return Array.from(groups, ([label, items]) => ({ label, items }))
})
const explanationCount = computed(() => workItems.value.filter(x => x.explanation && x.item.source === 'feature-rule').length)
function areaFromPath(path: string): string {
  if (/IntegrationTests\/|\/tests\/|\.spec\.ts$/i.test(path)) return 'Kiểm thử'
  if (path.startsWith('frontend/')) return 'Frontend'
  if (/\/Migrations\/|Persistence\/|\/Entities\//i.test(path)) return 'CSDL'
  if (/\/Endpoints\/|\/Program\.cs$/i.test(path)) return 'API'
  if (/\/Services\//i.test(path)) return 'AI/Backend'
  return 'Backend khác'
}
function parseArray<T>(raw?: string): T[] {
  try { const value: unknown = JSON.parse(raw || '[]'); return Array.isArray(value) ? value as T[] : [] }
  catch { return [] }
}
function failure(e: unknown): string {
  if (e instanceof HttpError) return e.payload?.message || `API lỗi ${e.status}`
  return e instanceof Error ? e.message : 'Đã xảy ra lỗi.'
}
function fmt(date: string | null | undefined): string { return date ? new Date(date).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour12: false }) : 'Chưa có' }
function historyTime(date: string): string {
  const parsed = new Date(date)
  return Number.isNaN(parsed.getTime()) ? 'Chưa có thời gian' : new Intl.DateTimeFormat('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh', day: '2-digit', month: '2-digit', year: 'numeric',
    hour: '2-digit', minute: '2-digit', hour12: false,
  }).format(parsed)
}
function compareLink(): string | undefined {
  if (!active.value || !shaOkay(active.value.baseSha) || !shaOkay(active.value.headSha)) return undefined
  try {
    const url = new URL(active.value.repositoryUrl || '')
    if (url.protocol !== 'https:' || url.hostname !== 'github.com' || url.port || url.username || url.password ||
        url.pathname.split('/').filter(Boolean).length !== 2) return undefined
    return `${url.origin}${url.pathname.replace(/\/$/, '')}/compare/${active.value.baseSha}...${active.value.headSha}`
  } catch { return undefined }
}
async function retryAi() {
  if (!active.value || busy.value || loading.value || !canRun.value || !aiUnavailable.value) return
  manualShaMode.value = true
  baseSha.value = active.value.baseSha
  headSha.value = active.value.headSha
  await start(!active.value.modelName.includes('|gp-web-v5.5'))
}
function downloadReport() {
  if (!active.value) return
  const blob = new Blob([JSON.stringify({ ...active.value, files: files.value, evidence: evidence.value }, null, 2)],
    { type: 'application/json;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = `git-progress-${active.value.baseSha.slice(0, 8)}-${active.value.headSha.slice(0, 8)}.json`
  link.click()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}
function stopPolling() { if (timer) clearTimeout(timer); timer = undefined }
function poll() {
  stopPolling()
  if (disposed || !active.value || !['PENDING', 'RUNNING'].includes(active.value.status)) return
  const id = active.value.id, repo = repositoryId.value, version = scopeVersion, view = viewVersion
  timer = setTimeout(async () => {
    try {
      const report = await gitProgressApi.get(id)
      if (!sameScope(version, repo) || view !== viewVersion || active.value?.id !== id) return
      if (report.projectId !== projectId.value || report.repositoryLinkId !== repo) return
      acceptReport(report)
      const rows = await gitProgressApi.list(repo)
      if (!sameScope(version, repo) || view !== viewVersion || active.value?.id !== id) return
      runs.value = rows
    } catch (e) { if (sameScope(version, repo) && view === viewVersion) error.value = failure(e) }
    if (sameScope(version, repo) && view === viewVersion) poll()
  }, 4000)
}
async function loadProjects() {
  loading.value = true; error.value = ''
  try {
    const rows = await projectProgressApi.projects()
    if (disposed) return
    projects.value = rows
    const wanted = typeof route.query.projectId === 'string' ? route.query.projectId : ''
    projectId.value = rows.find(p => p.id === wanted)?.id || rows[0]?.id || ''
  } catch (e) { if (!disposed) error.value = failure(e) }
  finally { if (!projectId.value) loading.value = false }
}
async function loadRepos() {
  const version = ++scopeVersion, project = projectId.value
  ++viewVersion; ++actionVersion; stopPolling()
  repos.value = []; repositoryId.value = ''; active.value = null; runs.value = []; commits.value = []
  busy.value = false; viewing.value = false; fetchedAt.value = null; deletingId.value = ''; error.value = ''; info.value = ''
  loading.value = !!project
  if (!project) return
  try {
    const rows = await githubApi.list(project)
    if (disposed || version !== scopeVersion || project !== projectId.value) return
    repos.value = rows
    const requestedRun = typeof route.query.runId === 'string' ? route.query.runId : ''
    let requestedRepository = typeof route.query.repositoryId === 'string' ? route.query.repositoryId : ''
    if (requestedRun) {
      try {
        const report = await gitProgressApi.get(requestedRun)
        if (disposed || version !== scopeVersion) return
        if (report.projectId === project && rows.some(r => r.id === report.repositoryLinkId)) requestedRepository = report.repositoryLinkId
      } catch { /* A deleted history link must not prevent loading repositories. */ }
    }
    repositoryId.value = rows.find(r => r.id === requestedRepository)?.id || rows[0]?.id || ''
  } catch (e) { if (!disposed && version === scopeVersion) error.value = failure(e) }
  finally { if (version === scopeVersion) loading.value = false }
}
async function refreshCommits(reset = false) {
  const repo = repositoryId.value, version = scopeVersion
  if (!repo) return
  try {
    const rows = latestTwentyValidCommits((await githubApi.commits(repo)).items)
    if (!sameScope(version, repo)) return
    commits.value = rows
    if (reset) { headSha.value = rows[0]?.sha || ''; baseSha.value = rows[1]?.sha || '' }
    else if (!manualShaMode.value && (!rows.some(c => c.sha === baseSha.value) || !rows.some(c => c.sha === headSha.value))) {
      manualShaMode.value = true
      info.value = 'Đã làm mới commit. Giữ cặp đang chọn ở chế độ nhập SHA vì có mốc ngoài danh sách mới.'
    } else info.value = 'Đã làm mới danh sách commit; báo cáo đang xem được giữ nguyên.'
    if (rows.length < 2) info.value = 'Repository chưa có đủ hai commit để chọn. Có thể bật nhập SHA thủ công nếu cần.'
  } catch (e) { if (sameScope(version, repo)) error.value = `Không đọc được commit GitHub. ${failure(e)} Có thể nhập SHA thủ công.` }
}
async function reloadCommits() {
  if (loading.value || busy.value) return
  const repo = repositoryId.value, version = scopeVersion
  loading.value = true; error.value = ''; info.value = ''
  try { await refreshCommits() } finally { if (sameScope(version, repo)) loading.value = false }
}
async function loadHistory() {
  const version = ++scopeVersion, repo = repositoryId.value
  ++viewVersion; ++actionVersion; stopPolling()
  runs.value = []; active.value = null; commits.value = []; baseSha.value = ''; headSha.value = ''; manualShaMode.value = false
  historyQuery.value = ''; fetchedAt.value = null; viewing.value = false; busy.value = false; deletingId.value = ''
  loading.value = !!repo; error.value = ''; info.value = ''
  if (!repo) return
  // Loading commit choices and saved reports are independent; either can fail separately.
  await Promise.allSettled([
    refreshCommits(true),
    (async () => {
      try {
        const rows = await gitProgressApi.list(repo)
        if (!sameScope(version, repo)) return
        runs.value = rows
        const requested = typeof route.query.runId === 'string' ? route.query.runId : ''
        const id = rows.find(row => row.id === requested)?.id || rows[0]?.id
        if (id) await show(id)
      } catch (e) { if (sameScope(version, repo)) error.value = failure(e) }
    })(),
  ])
  if (sameScope(version, repo)) loading.value = false
}
async function show(id: string) {
  const version = scopeVersion, repo = repositoryId.value, view = ++viewVersion
  stopPolling(); error.value = ''; active.value = null; fetchedAt.value = null; viewing.value = true
  try {
    const report = await gitProgressApi.get(id)
    if (!sameScope(version, repo) || view !== viewVersion) return
    if (report.projectId !== projectId.value || report.repositoryLinkId !== repo) throw new Error('Báo cáo không thuộc đồ án và repository đang chọn.')
    acceptReport(report); poll()
  } catch (e) { if (sameScope(version, repo) && view === viewVersion) error.value = failure(e) }
  finally { if (view === viewVersion) viewing.value = false }
}
async function removeFailed(run: GitProgressRunListItem) {
  if (!['FAILED', 'COMPLETED'].includes(run.status) || !canRun.value || deletingId.value || busy.value) return
  if (!window.confirm('Xóa kết quả phân tích này khỏi lịch sử? Bản nộp Word và repository sẽ được giữ nguyên.')) return
  const requestedRepository = repositoryId.value, version = scopeVersion
  deletingId.value = run.id; error.value = ''; info.value = ''
  try {
    await gitProgressApi.removeFailed(run.id)
    if (!sameScope(version, requestedRepository)) return
    const rows = await gitProgressApi.list(requestedRepository)
    if (!sameScope(version, requestedRepository)) return
    runs.value = rows
    if (active.value?.id === run.id) {
      stopPolling(); active.value = null
      if (runs.value[0]) await show(runs.value[0].id)
    }
    info.value = 'Đã xóa kết quả phân tích khỏi lịch sử.'
  } catch (e) { if (sameScope(version, requestedRepository)) error.value = failure(e) }
  finally { if (sameScope(version, requestedRepository)) deletingId.value = '' }
}
async function start(force = true) {
  if (!ready.value || busy.value || loading.value) return
  const repo = repositoryId.value, version = scopeVersion, action = ++actionVersion
  const base = baseSha.value.trim(), head = headSha.value.trim(), resume = force ? undefined : active.value?.id
  busy.value = true; error.value = ''; info.value = ''
  try {
    const created = await gitProgressApi.start(repo, base, head, force, resume)
    if (!sameScope(version, repo) || action !== actionVersion) return
    const rows = await gitProgressApi.list(repo)
    if (!sameScope(version, repo) || action !== actionVersion) return
    runs.value = rows
    await show(created.id)
    if (!sameScope(version, repo) || action !== actionVersion) return
    info.value = created.status === 'RUNNING' ? 'Lượt phân tích này đang chạy. Kết quả sẽ tự cập nhật.' : force ? 'Đã tạo lượt phân tích mới; backend đang lấy Git diff và gọi Ollama.' : 'Đã xếp hàng phân tích tiếp; các đoạn đã đọc được giữ lại.'
  } catch (e) { if (sameScope(version, repo) && action === actionVersion) error.value = failure(e) }
  finally { if (action === actionVersion) busy.value = false }
}
watch(projectId, () => { void loadRepos() })
watch(repositoryId, value => { if (value) void loadHistory() })
watch(() => [route.query.projectId, route.query.repositoryId, route.query.runId], () => {
  const wantedProject = String(route.query.projectId || ''), wantedRepo = String(route.query.repositoryId || ''), wantedRun = String(route.query.runId || '')
  if (wantedProject && wantedProject !== projectId.value && projects.value.some(p => p.id === wantedProject)) { projectId.value = wantedProject; return }
  if (wantedRepo && wantedRepo !== repositoryId.value && repos.value.some(r => r.id === wantedRepo)) { repositoryId.value = wantedRepo; return }
  if (wantedRun && wantedRun !== active.value?.id && runs.value.some(r => r.id === wantedRun)) void show(wantedRun)
})
onMounted(() => { void loadProjects(); clockTimer = setInterval(() => { clock.value = Date.now() }, 1000) })
onUnmounted(() => { disposed = true; ++scopeVersion; ++viewVersion; stopPolling(); if (clockTimer) clearInterval(clockTimer) })

const { listQuery, canSearch, filterList, matches: listMatches } = useListSearch(true)
</script>

<template>
  <section class="git-progress-v11">
    <header>
      <small class="gp-eyebrow">GITHUB VÀ BÁO CÁO</small>
      <h2>Phân tích tiến độ giữa hai commit</h2>
      <p>AI nhóm các thay đổi ở nhiều file thành từng chức năng sinh viên đã thực hiện, giải thích cách triển khai và dẫn dòng Git để giảng viên đối chiếu.</p>
      <RouterLink :to="{ path: '/ai-analysis', query: { projectId, repositoryId, runId: active?.id, tab: 'analysis' } }">Quay lại Phân tích AI</RouterLink>
    </header>
    <p v-if="error" class="alert err" role="alert">{{ error }}</p>
    <p v-if="info" class="alert" role="status">{{ info }}</p>
    <div class="gp-controls panel">
      <h3 class="gp-form-title">Chọn phạm vi phân tích</h3>
      <label class="gp-project">Đồ án
        <select aria-label="Project" v-model="projectId" :disabled="loading">
          <option v-for="p in projects" :key="p.id" :value="p.id">{{ p.topicTitle || 'Đồ án chưa đặt tên' }} · {{ p.studentName || 'Chưa có tên sinh viên' }}</option>
        </select>
      </label>
      <label class="gp-repository">Repository GitHub
        <select aria-label="Repository" v-model="repositoryId" :disabled="loading">
          <option v-for="r in repos" :key="r.id" :value="r.id">{{ r.repositoryUrl }}</option>
        </select>
      </label>
      <label class="gp-manual-toggle">
        <input v-model="manualShaMode" type="checkbox" :disabled="busy || loading" />
        Nhập SHA thủ công (ngoài 20 commit gần nhất)
      </label>
      <label class="gp-base">Commit cũ (Base)
        <input v-if="manualShaMode" v-model.trim="baseSha" placeholder="SHA đủ 40 ký tự" autocomplete="off"
          :disabled="busy || loading" />
        <select v-else v-model="baseSha" :disabled="busy || loading || commits.length < 2">
          <option value="" disabled>Chọn commit cũ</option>
          <option v-for="c in commits" :key="c.sha" :value="c.sha">{{ formatCommitChoice(c) }}</option>
        </select>
        <small v-if="!manualShaMode && baseSha" class="commit-meta">{{ commitMeta(baseSha) }}</small>
      </label>
      <label class="gp-head">Commit mới (Head)
        <input v-if="manualShaMode" v-model.trim="headSha" placeholder="SHA đủ 40 ký tự" autocomplete="off"
          :disabled="busy || loading" />
        <select v-else v-model="headSha" :disabled="busy || loading || commits.length < 2">
          <option value="" disabled>Chọn commit mới</option>
          <option v-for="c in commits" :key="c.sha" :value="c.sha">{{ formatCommitChoice(c) }}</option>
        </select>
        <small v-if="!manualShaMode && headSha" class="commit-meta">{{ commitMeta(headSha) }}</small>
      </label>
      <p v-if="shaOkay(baseSha) && shaOkay(headSha)" class="gp-selected-pair">Cặp đang chọn: <strong>{{ baseSha.slice(0, 8) }} → {{ headSha.slice(0, 8) }}</strong><span>Chỉ dùng khi bấm Phân tích mới</span></p>
      <p v-if="!manualShaMode && commits.length > 0 && !commitOrderOkay" class="gp-selection-error">
        Commit cũ phải nằm trước commit mới trong danh sách GitHub.
      </p>
      <button class="gp-analyze" :disabled="!ready || busy || loading" @click="start(true)">{{ busy ? 'Đang gửi…' : 'Phân tích mới' }}</button>
      <button class="secondary gp-refresh" :disabled="loading || busy || !repositoryId" @click="reloadCommits">Làm mới commit</button>
      <GitProgressSchedules v-if="canRun && projectId" :key="projectId" :project-id="projectId"
        :repository-id="repositoryId" :reports="runs" @reports-changed="refreshScheduledHistory" />
    </div>
    <p class="hint">Danh sách lấy tối đa 20 commit gần nhất của branch mặc định trên GitHub (SHA · nội dung · tác giả · ngày).
      Mặc định chọn 2 commit mới nhất. Có thể bật nhập SHA thủ công để so sánh mốc cũ hơn.
      Backend luôn xác minh commit mới là hậu duệ của commit cũ trước khi phân tích.</p>

    <div v-if="repositoryId" class="gp-columns">
      <section class="panel history">
        <h3>Báo cáo đã lưu <span class="gp-count" aria-label="Số báo cáo">{{ runs.length }}</span></h3>
        <p v-if="!runs.length">Chưa có báo cáo.</p>
        <p class="hint history-intro">Bản mới nhất của mỗi cặp commit.</p>
        <label class="gp-history-search">Tìm cặp commit
          <span class="history-search-field">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" aria-hidden="true"><circle cx="10.5" cy="10.5" r="6.5" /><path d="m16 16 4 4" /></svg>
            <input v-model="historyQuery" type="search" placeholder="Nhập SHA cũ hoặc mới…" />
          </span>
        </label>
        <p v-if="historyQuery && !historyRuns.length" class="hint">Không có cặp commit phù hợp.</p>
        <div v-for="run in historyRuns" :key="run.id" class="history-row">
          <button type="button" class="history-item" :class="{ active: active?.id === run.id }" :aria-pressed="active?.id === run.id" @click="show(run.id)">
            <span class="history-pair"><code>{{ run.baseSha.slice(0, 8) }}</code><span class="history-arrow" aria-hidden="true">→</span><code>{{ run.headSha.slice(0, 8) }}</code></span>
            <span class="history-state" :class="[run.status.toLowerCase(), { incomplete: run.partialCoverage }]">{{ runLabel(run) }}</span>
            <span class="history-item-footer"><time :datetime="run.createdAt">{{ historyTime(run.createdAt) }}</time><span v-if="active?.id === run.id" class="history-selected">✓ Đang xem</span></span>
          </button>
          <button v-if="['FAILED', 'COMPLETED'].includes(run.status) && canRun" class="remove-failed" :disabled="!!deletingId || busy || loading" @click="removeFailed(run)">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true"><path d="M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13M10 10v7m4-7v7" /></svg>{{ deletingId === run.id ? 'Đang xóa…' : 'Xóa kết quả' }}
          </button>
        </div>
      </section>
      <section class="panel results">
        <template v-if="active">
          <div class="gp-result-heading">
            <div><small class="gp-eyebrow">BÁO CÁO ĐANG XEM</small><h3>{{ active.baseSha.slice(0, 8) }} → {{ active.headSha.slice(0, 8) }}</h3>
              <p class="hint">{{ active.completedAt ? 'Hoàn tất lúc' : 'Tạo lúc' }} {{ fmt(active.completedAt || active.createdAt) }} · Giờ Việt Nam</p>
            </div>
            <span class="gp-status" :class="{ warning: aiIncomplete || active.status === 'FAILED', running: ['PENDING','RUNNING'].includes(active.status) }">{{ runLabel(active, aiIncomplete) }}</span>
            <button v-if="active.status === 'COMPLETED'" class="gp-download secondary" @click="downloadReport">Tải JSON</button>
          </div>
          <p v-if="viewedDifferentPair" class="gp-pair-notice">Báo cáo này khác cặp đang chọn ở trên. Chọn trong lịch sử để xem; bấm Phân tích mới để xử lý cặp đang chọn.</p>
          <GitProgressStages :report="active" />
          <p v-if="elapsed" class="hint" role="status">Đã chờ {{ elapsed }} · Kết quả tự cập nhật mỗi 4 giây.</p>
          <p v-if="fetchedAt" class="hint gp-fetch-time">Dữ liệu tải lúc {{ fmt(fetchedAt) }}</p>
          <p v-if="groupingFailureMessage" class="hint">Lý do chưa gom xong: {{ groupingFailureMessage }}</p>
          <p v-if="active.status === 'FAILED'" class="alert err" role="alert">{{ active.errorMessage }}</p>
          <template v-if="active.status === 'COMPLETED'">
            <p v-if="aiUnavailable" class="alert" role="status">
              {{ aiDiagnosticSummary }} <span v-if="!groupingOnlyIncomplete">Báo cáo Git hoàn tất, phần AI chưa hoàn tất.</span>
            </p>
            <button v-if="aiUnavailable && canRun" class="secondary" :disabled="busy || loading" @click="retryAi">
              {{ groupingOnlyIncomplete ? 'Tiếp tục gom chức năng' : 'Phân tích tiếp các đoạn còn lại' }}
            </button>
            <div class="metrics">
              <div><b>{{ active.totalCommits }}</b><small>Commit mới</small></div>
              <div><b>{{ active.totalFiles }}</b><small>File thay đổi</small></div>
              <div><b>+{{ active.additions }}</b><small>Dòng thêm</small></div>
              <div><b>-{{ active.deletions }}</b><small>Dòng xóa</small></div>
            </div>
            <p v-if="aiIncomplete && !groupingOnlyIncomplete" class="alert err" role="alert">{{ INCOMPLETE_GIT_MESSAGE }}</p>
            <p v-if="completeFilteredScope" class="hint" role="status">{{ COMPLETE_FILTERED_SCOPE_MESSAGE }}. Đã lọc {{ aiDiagnostics?.skippedLines }} dòng vì an toàn hoặc độ dài; các dòng này không được gửi AI hoặc dùng làm bằng chứng.</p>
            <p class="gp-scope-summary">{{ files.length }}/{{ active.totalFiles }} file sau lọc · {{ workItems.length }} nhóm công việc đang hiển thị<span v-if="(aiDiagnostics?.eligibleFiles ?? 0) > 0"> · AI đã đọc {{ aiDiagnostics?.fullyAnalyzedFiles ?? 0 }}/{{ aiDiagnostics?.eligibleFiles }} file</span><span v-if="(aiDiagnostics?.plannedBatches ?? 0) > 0"> · {{ aiDiagnostics?.completedBatches ?? 0 }}/{{ aiDiagnostics?.plannedBatches }} lượt</span></p>
            <p v-if="compareLink()"><a :href="compareLink()" target="_blank" rel="noopener noreferrer">Xem đối chiếu gốc trên GitHub ↗</a></p>
            <details class="gp-ai-diagnostics">
              <summary>Phạm vi đọc và kiểm tra AI</summary>
              <p class="hint">Số nhóm đang hiển thị: <strong>{{ workItems.length }}</strong>. Số liệu chẩn đoán và tóm tắt gốc bên dưới được giữ từ lúc tạo báo cáo.</p>
            <details class="gp-original-summary"><summary>Tóm tắt gốc đã lưu</summary><p>{{ active.summary }}</p></details>
            <p class="hint">AI {{ active.modelName.split('|run:')[0] }}
              <span v-if="!aiUnavailable || diffReadComplete">· đã gửi đoạn diff của {{ active.sentFiles }} file.</span>
              <span v-else>· chưa hoàn tất lượt phân tích.</span>
              <span v-if="groupingOnlyIncomplete"> Đọc diff đã xong; còn bước gom chức năng.</span>
              <span v-else-if="active.partialCoverage">Phạm vi phân tích chưa đầy đủ; xem chi tiết bên dưới.</span>
            </p>
            <p v-if="aiDiagnostics?.contextStatus" class="hint">
              <template v-if="aiDiagnostics.contextExcerpts">
                Đã lấy được {{ aiDiagnostics.contextExcerpts }} đoạn code ngữ cảnh của {{ aiDiagnostics.contextFiles }} file
                tại các commit đã chọn. Đây là mẫu có giới hạn, không phải toàn bộ dự án.
                <span v-if="aiDiagnostics.contextStatus === 'partial'">Chỉ lấy được ngữ cảnh ở một mốc; chưa đủ để đối chiếu cả hai phiên bản.</span>
              </template>
              <template v-else>Không lấy được code ngữ cảnh phù hợp; kết quả chỉ dựa trên diff.</template>
            </p>

              <p>{{ aiDiagnosticSummary }}</p>
              <template v-if="aiDiagnostics">
                <p v-if="aiDiagnostics.coverageStatus && aiDiagnostics.coverageStatus !== 'unknown'" class="hint">
                  <b>Phạm vi đọc diff:</b>
                  {{ aiDiagnostics.fullyAnalyzedFiles ?? 0 }}/{{ aiDiagnostics.eligibleFiles ?? 0 }} file đủ điều kiện
                  được Ollama xử lý hết patch an toàn;
                  {{ aiDiagnostics.completedBatches ?? 0 }}/{{ aiDiagnostics.plannedBatches ?? 0 }} lượt hoàn tất.
                  <template v-if="aiDiagnostics.coverageStatus === 'partial'">
                    Phân tích một phần:
                    {{ aiDiagnostics.missingPatchFiles ?? 0 }} file thiếu patch,
                    {{ aiDiagnostics.truncatedBatches ?? 0 }} đoạn vượt giới hạn,
                    {{ aiDiagnostics.failedBatches ?? 0 }} lượt gọi chưa hoàn tất.
                  </template>
                  <template v-else-if="aiDiagnostics.coverageStatus === 'no-readable-patch'">
                    Không có patch văn bản phù hợp để gửi cho AI.
                  </template>
                  <template v-else>Không còn đoạn patch an toàn nào bị bỏ qua trong số file đủ điều kiện.</template>
                  <span v-if="(aiDiagnostics.skippedLines ?? 0) > 0"> Đã lọc {{ aiDiagnostics.skippedLines }} dòng vì an toàn hoặc độ dài; không gửi AI, không dùng làm bằng chứng và không phải đoạn còn chờ phân tích.</span>
                </p>
                <div v-if="!aiUnavailable" class="gp-diag-metrics">
                  <span>Diff đã đọc: <b>{{ aiDiagnostics.sentFiles }} file</b></span>
                  <span>Dòng bằng chứng dùng để nhóm chức năng: <b>{{ aiDiagnostics.featureEvidenceLines ?? 0 }}</b></span>
                  <span>Nhóm công việc đang hiển thị: <b>{{ workItems.length }}</b></span>
                </div>
                <p v-if="aiDiagnostics.modelItems > aiDiagnostics.parsedCandidates" class="hint">
                  {{ aiDiagnostics.modelItems - aiDiagnostics.parsedCandidates }} item thiếu cấu trúc tối thiểu.
                </p>
                <p v-if="aiDiagnostics.ruleFallbackItems > 0" class="hint">
                  Có {{ aiDiagnostics.ruleFallbackItems }} phát hiện dự phòng từ quy tắc, không phải nhận xét Ollama.
                </p>
                <p v-if="rejectionRows.length"><b>Phân loại nhận xét sau kiểm tra (các nhóm loại trừ nhau):</b></p>
                <ul v-if="rejectionRows.length">
                  <li v-for="row in rejectionRows" :key="row.label">{{ row.label }}: {{ row.value }}</li>
                </ul>
                <p v-if="rejectionRows.length" class="hint">
                  Tổng mô tả chưa đạt yêu cầu: {{ aiDiagnostics.rejections.weakDescription }}
                  (gồm mô tả quá dài/ngắn, thiếu căn cứ, sai ý nghĩa dòng code, chung chung hoặc thiếu hành động).
                  {{ aiDiagnostics.rejections.eligible }} nhận xét còn lại sau khi chọn và gộp;
                  không cộng weakDescription thêm lần nữa.
                </p>
                <p><b>Báo cáo chức năng theo mục tiêu người dùng:</b> {{ explanationDiagnosticSummary }}</p>
                <p class="hint">
                  Ollama trả {{ aiDiagnostics.featureReportModelItems ?? 0 }} nhóm,
                  {{ aiDiagnostics.featureReportCandidates ?? 0 }} nhóm đủ cấu trúc,
                  {{ aiDiagnostics.featureReportAccepted ?? 0 }} nhóm được giữ;
                  {{ aiDiagnostics.featureReportRejectedEvidence ?? 0 }} tham chiếu không được sử dụng (sai ID, không an toàn hoặc không hỗ trợ mô tả).
                </p>
                <p v-if="(aiDiagnostics.featureEvidenceOmitted ?? 0) > 0" class="hint">
                  Còn {{ aiDiagnostics.featureEvidenceOmitted }} dòng bằng chứng chưa đưa vào lượt gom chức năng do giới hạn prompt; cần đọc phần danh sách file và diff để đối chiếu bổ sung.
                </p>
              </template>
              <p class="hint">Chỉ lưu số lượng và nhóm lý do; không lưu câu trả lời thô của Ollama trong chẩn đoán.</p>
            </details>
            <p v-if="groupingOnlyIncomplete && !hasDiffWorkReport && !hasDiffFeatureFallback" class="alert">Đây là các ý sơ bộ đang chờ gom, chưa phải danh sách chức năng cuối. Điều kiện kiểm tra, giao dịch và chỉ mục sẽ nằm trong luồng chức năng hoặc nhóm bổ sung.</p>
            <details class="gp-work-report" :open="!groupingOnlyIncomplete || hasDiffWorkReport || hasDiffFeatureFallback">
            <summary>{{ groupingOnlyIncomplete && !hasDiffWorkReport && !hasDiffFeatureFallback ? `Xem các nhóm sơ bộ đang chờ gom (${groupedFeatureCount || workItems.length} ý)` : 'Chức năng và bằng chứng Git' }}</summary>
            <h4>{{ hasDiffWorkReport ? 'Các công việc có bằng chứng từ Git diff' : hasDiffFeatureFallback ? 'Các thao tác API có bằng chứng Git (đối chiếu)' : hasAiFeatureReport ? 'AI tổng hợp các chức năng sinh viên đã thực hiện' : 'Các công việc có bằng chứng từ thay đổi mã nguồn' }} ({{ groupedFeatureCount || workItems.length }})</h4>
            <p class="hint" v-if="hasDiffWorkReport">Các thao tác GitHub liên quan và mã kiểm thử tương ứng được trình bày cùng nhau; mức xác minh của mỗi nhóm phản ánh những dòng mã đã đối chiếu.</p>
            <p class="hint" v-else-if="hasDiffFeatureFallback">
              Những nhóm chỉ dựa vào khai báo tuyến API được tách thành thao tác riêng. Mỗi mục trích dòng tuyến API và
              có thể kèm mã frontend/handler liên quan trực tiếp nếu có dòng thay đổi tương ứng; không chứng minh chức năng đã chạy đúng.
            </p>
            <p class="hint" v-else-if="hasAiFeatureReport">
              Một phiên bản có thể có nhiều chức năng. AI gom các thay đổi frontend, backend, dữ liệu và kiểm thử
              cùng phục vụ một mục tiêu thành một chức năng; mỗi bước đều có dòng Git để đối chiếu.
            </p>
            <p class="hint" v-else>
              Chưa tạo được báo cáo chức năng AI đủ căn cứ. Các nhóm dự phòng dưới đây chỉ mô tả thay đổi thấy trong Git diff.
            </p>
            <p v-if="!workItems.length">Không có nhóm chức năng đủ bằng chứng trong phạm vi diff đã chọn; điều này không chứng minh sinh viên chưa làm việc.</p>
            <ListSearch v-if="canSearch" v-model="listQuery" :items="[...files, ...workItems.map(row => row.item), ...reviewItems]" label="Tìm nội dung báo cáo Git" />
            <GitProgressVerificationFilter v-model="verificationFilter" :counts="verificationTotals" />
            <p v-if="!evidenceGroups.length && !filteredReviews.length">Không có nhóm ở mức xác minh đã chọn.</p>
            <section v-for="group in evidenceGroups" :key="group.area" class="evidence-group">
              <h5 v-if="!hasAiFeatureReport">{{ group.area }} · {{ group.items.length }} {{ groupedFeatureCount ? 'nhóm công việc' : 'nhận xét' }}</h5>
              <article v-for="(row, i) in group.items" :key="row.item.featureId || row.item.factId || i" class="evidence feature-report-card">
                <details class="gp-feature-disclosure">
                <summary><span class="feature-report-title">{{ row.item.title || row.item.description }}</span><span class="gp-verification-badge" :class="verificationOf(row.item).level">{{ verificationOf(row.item).label }}</span><span class="gp-evidence-toggle">Xem bằng chứng Git</span></summary>
                <div class="gp-feature-body">
                <p v-if="hasAiFeatureReport"><strong>Sinh viên đã làm gì?</strong> {{ row.item.description }}</p>
                <p v-else>{{ row.item.description }}</p>
                <div v-if="hasAiFeatureReport && row.item.components?.length" class="feature-components">
                  <span v-for="component in row.item.components" :key="component">{{ component }}</span>
                </div>
                <div v-if="hasAiFeatureReport && row.item.technologies?.length" class="feature-technologies">
                  <strong>Công nghệ/cơ chế có bằng chứng:</strong>
                  <span v-for="technology in row.item.technologies" :key="technology">{{ technology }}</span>
                </div>
                <div v-if="hasAiFeatureReport && row.item.steps?.length" class="feature-steps-block">
                  <strong>Cách triển khai theo bằng chứng code</strong>
                  <ol class="feature-steps">
                    <li v-for="(step, stepIndex) in row.item.steps" :key="stepIndex">
                      <p>{{ step.detail }}</p>
                      <details class="feature-step-evidence">
                        <summary>Bằng chứng bước này ({{ step.citations?.length ?? 0 }} dòng)</summary>
                        <div v-for="(citation, citationIndex) in step.citations" :key="citationIndex" class="gp-citation">
                          <small>{{ citation.file }}</small>
                          <pre>{{ citation.evidence }}</pre>
                        </div>
                      </details>
                    </li>
                  </ol>
                </div>
                <GitProgressVerificationPanel :item="row.item" />
                <details v-if="hasAiFeatureReport && row.item.citations?.length" class="feature-all-evidence">
                  <summary>Tất cả file và dòng Git liên quan ({{ row.item.citations.length }})</summary>
                  <div v-for="(citation, j) in row.item.citations" :key="j" class="gp-citation">
                    <small>{{ citation.file }}</small>
                    <pre>{{ citation.evidence }}</pre>
                  </div>
                </details>
                <div v-else-if="!hasAiFeatureReport && row.item.citations?.length" class="gp-citations">
                  <div v-for="(citation, j) in row.item.citations" :key="j" class="gp-citation">
                    <small>{{ citation.file }}</small>
                    <pre>{{ citation.evidence }}</pre>
                  </div>
                </div>
                <template v-else-if="!hasAiFeatureReport"><b>{{ row.item.file }}</b><pre>{{ row.item.evidence }}</pre></template>
                <div v-if="row.explanation" class="gp-ai-note">
                  <strong>Ý nghĩa do AI diễn giải (tham khảo)</strong>
                  <p>{{ row.explanation }}</p>
                </div>
                </div></details>
              </article>
            </section>
            <section v-if="filteredReviews.length" class="verification-review-section">
              <h4>Cần kiểm tra lại ({{ filteredReviews.length }})</h4>
              <p class="hint">Các nhận xét dưới đây chưa được xác nhận là công việc đã thực hiện.</p>
              <article v-for="(item, i) in filteredReviews" :key="item.featureId || i" class="evidence feature-report-card">
                <b>{{ item.title }}</b>
                <p><strong>Nhận xét cần đối chiếu lại:</strong> {{ item.description }}</p>
                <GitProgressVerificationPanel :item="item" />
                <details v-if="item.citations?.length">
                  <summary>Xem dòng Git đã trích dẫn (chưa đủ chứng minh nhận xét)</summary>
                  <div v-for="(citation, j) in item.citations" :key="j" class="gp-citation">
                    <small>{{ citation.file }}</small><pre>{{ citation.evidence }}</pre>
                  </div>
                </details>
              </article>
            </section>
            </details>
            <details v-if="supplemental.length" class="gp-supplemental">
              <summary>Chi tiết kỹ thuật đã đối chiếu diff ({{ supplemental.length }}, không tính thành {{ supplemental.length }} chức năng)</summary>
              <p class="hint">Phân nhóm theo đường dẫn nguồn, không suy ra mức hoàn thành. Chỉ xác nhận dòng được thêm; kiểm thử có mã không đồng nghĩa đã chạy đạt.</p>
              <section v-for="group in supplementalGroups" :key="group.label">
                <h5>{{ group.label }} · {{ group.items.length }} chi tiết</h5>
                <article v-for="(extra, j) in filterList(group.items)" :key="j" class="evidence">
                  <p>{{ extra.description }}</p>
                  <small>{{ extra.file }}</small>
                  <pre>{{ extra.evidence }}</pre>
                </article>
              </section>
            </details>
            <details>
              <summary>Danh sách file sau lọc ({{ files.length }}/{{ active.totalFiles }})</summary>
              <p v-if="active.totalFiles > files.length" class="hint">
                GitHub trả về {{ active.totalFiles }} file; {{ active.totalFiles - files.length }} file
                không được đưa vào danh sách chi tiết theo chính sách đường dẫn/bản sao lưu.
                Số liệu Git ở trên vẫn bao gồm các file đó.
              </p>
              <div v-for="f in filterList(files)" :key="f.path" class="file-line">
                <span>{{ f.status }} · {{ f.path }}</span>
                <small>+{{ f.additions }} / -{{ f.deletions }}</small>
              </div>
            </details>
          </template>
        </template>
        <p v-else class="gp-empty">{{ loading || viewing ? 'Đang tải dữ liệu…' : 'Chọn báo cáo đã lưu hoặc bấm Phân tích mới để bắt đầu.' }}</p>
      </section>
    </div>
  </section>
</template>

<style scoped>
.gp-analysis-stages { margin: 1rem 0; padding: .8rem 1rem; border: 1px solid #dbe3ef; border-radius: 12px; background: #f5f8ff; }
.gp-analysis-stages p { margin: .35rem 0; }
.git-progress-v11 { max-width: 1200px; margin: 0 auto; display: grid; gap: 1rem; }
.git-progress-v11 h2 { margin: .3rem 0; }
.git-progress-v11 header small,.hint { color: var(--text-muted,#64748b); font-size: .9rem; }
.panel { padding: 1rem; border-radius: 10px; border: 1px solid #cbd5e1; }
.gp-controls { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)) auto auto; align-items:end; gap:.8rem; }
.gp-controls .gp-project { grid-column:1 / 3; }.gp-controls .gp-repository { grid-column:3 / 5; }
.gp-base { grid-column:1; }.gp-head { grid-column:2; }.gp-analyze { grid-column:3; }.gp-refresh { grid-column:4; }
@media(max-width:900px) { .gp-controls { grid-template-columns:repeat(2,minmax(0,1fr)); }.gp-controls .gp-project,.gp-controls .gp-repository { grid-column:1 / -1; }.gp-analyze { grid-column:1; }.gp-refresh { grid-column:2; } }
.gp-controls label { min-width:0; display: grid; gap: .4rem; }
.gp-controls input,.gp-controls select { min-height: 38px; padding: .5rem; background: var(--surface,#fff); color: inherit; border: 1px solid #94a3b8; border-radius: 6px; width: 100%; }
.gp-controls .gp-manual-toggle { grid-column:1 / -1; display:flex; align-items: center; gap: .5rem; }
.gp-controls .gp-manual-toggle input { min-height: 0; width: auto; }
.gp-selection-error { grid-column:1 / -1; margin: 0; color: #b91c1c; font-size: .9rem; }
button { cursor: pointer; padding: .65rem .8rem; background: #1d4ed8; border: 0; border-radius: 6px; color: white; }
button:disabled { opacity: .55; cursor: default; }
button.secondary { background: #475569; }
.gp-columns { display: grid; grid-template-columns: minmax(220px,1fr) minmax(0,2.2fr); gap: 1rem; }
@media (max-width: 800px) { .gp-columns { grid-template-columns: 1fr; } }
.history-row { margin-bottom: .7rem; }
.remove-failed { background: transparent; color: #b91c1c; border: 1px solid #fca5a5; padding: .4rem .65rem; border-radius: 6px; }
.history-item { text-align: left; display: grid; width: 100%; gap: .3rem; background: transparent; border: 1px solid #cbd5e1; color: inherit; margin-bottom: .45rem; }
.history-item.active { border-color: #2563eb; }
.history-item small { color: var(--text-muted,#64748b); }
.metrics { display: grid; grid-template-columns: repeat(4,minmax(0,1fr)); gap: .5rem; }
.metrics div { border-radius: 6px; padding: .7rem; background: rgba(100,116,139,.09); display: grid; gap: .2rem; }
.metrics b { font-size: 1.25rem; }
.metrics small { color: var(--text-muted,#64748b); }
.evidence-group { margin-top: 1rem; }
.evidence-group h5 { margin: .6rem 0; font-size: 1rem; }
.evidence { border-top: 1px solid #cbd5e1; padding-top: .8rem; margin-top: .8rem; }
.feature-report-card { padding: 1rem; border: 1px solid #cbd5e1; border-radius: 10px; background: var(--surface,#fff); }
.feature-report-title { display: block; font-size: 1.08rem; margin-bottom: .45rem; }
.feature-components { display: flex; flex-wrap: wrap; gap: .4rem; margin: .65rem 0; }
.feature-components span { border: 1px solid #94a3b8; border-radius: 999px; padding: .2rem .55rem; font-size: .8rem; }
.feature-technologies { display: flex; flex-wrap: wrap; align-items: center; gap: .4rem; margin: .65rem 0; font-size: .9rem; }
.feature-technologies span { background: rgba(37,99,235,.08); border-radius: 5px; padding: .2rem .5rem; }
.feature-steps-block { margin-top: .8rem; }
.feature-steps { padding-left: 1.35rem; display: grid; gap: .65rem; }
.feature-steps li > p { margin: .25rem 0; }
.feature-step-evidence,.feature-all-evidence { margin-top: .35rem; font-size: .9rem; }
.feature-step-evidence summary,.feature-all-evidence summary { cursor: pointer; color: var(--text-muted,#64748b); }
.feature-verification { margin-top: .8rem; padding: .6rem .75rem; border-radius: 6px; background: rgba(100,116,139,.08); font-size: .9rem; }
.gp-ai-diagnostics { border: 1px solid #cbd5e1; border-radius: 8px; padding: .7rem .9rem; background: rgba(100,116,139,.04); }
.gp-ai-diagnostics summary { cursor: pointer; font-weight: 600; }
.gp-ai-diagnostics p { margin: .55rem 0; }
.gp-ai-diagnostics ul { margin: .3rem 0 .8rem; padding-left: 1.5rem; }
.gp-diag-metrics { display: grid; grid-template-columns: repeat(2,minmax(0,1fr)); gap: .35rem; font-size: .9rem; }
@media (max-width: 600px) { .gp-diag-metrics { grid-template-columns: 1fr; } }
.gp-ai-note { border-left: 3px solid #64748b; padding: .55rem .85rem; margin: .7rem 0; background: rgba(100,116,139,.06); border-radius: 0 6px 6px 0; }
.gp-ai-note strong { font-size: .9rem; }
.gp-ai-note p { margin: .4rem 0 0; }
.evidence pre { white-space: pre-wrap; overflow-wrap: anywhere; background: rgba(100,116,139,.09); padding: .7rem; border-radius: 6px; }
.gp-citations { display: grid; gap: .45rem; }
.gp-citation small { font-family: ui-monospace, SFMono-Regular, Menlo, monospace; overflow-wrap: anywhere; color: var(--text-muted,#64748b); }
.gp-citation pre { margin: .2rem 0 .55rem; }
.file-line { display: flex; justify-content: space-between; flex-wrap: wrap; gap: .8rem; border-top: 1px solid #cbd5e1; padding: .4rem; }
.file-line small { color: var(--text-muted,#64748b); }
.err { color: #b91c1c; }
</style>

<style scoped src="../styles/gitProgressWorkspace.css"></style>
