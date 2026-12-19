<script setup lang="ts">
import ListSearch from '../components/ListSearch.vue'
import { useListSearch } from '../composables/useListSearch'
import {systemPreferences,refreshPreferences,preferencesError} from '../features/settings/systemPreferences'
import { computed, nextTick, onMounted, onUnmounted, ref, shallowRef, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useAuthStore } from '../stores/auth'
import { useIntegrationContext } from '../features/integration/integration.context'
import { weeklyReportsApi, currentWeek, type WeeklyReport } from '../features/integration/weeklyReports.api'
import type { WordComparisonHistoryItem } from '../features/integration/wordComparisonHistory.api'
import WordComparisonHistoryView from '../components/WordComparisonHistoryView.vue'
import GitProgressWordComparison from '../components/GitProgressWordComparison.vue'
import WeeklyReportStudentGuide from '../components/WeeklyReportStudentGuide.vue'

const props = withDefaults(defineProps<{ section?: 'weekly' | 'history' }>(), { section: 'weekly' })
const isHistory = computed(() => props.section === 'history')
const route = useRoute(), router = useRouter()
function showTab(tab: 'weekly' | 'history') {
  void router.push({ path: '/ai-analysis', query: { ...route.query, projectId: projectId.value || undefined, tab }, hash: route.hash })
}
const historyView = ref<InstanceType<typeof WordComparisonHistoryView>>()
const wordComparison = ref<InstanceType<typeof GitProgressWordComparison>>()
const historyRefresh = ref(0)
function comparisonSaved() { historyRefresh.value++; void load() }
function comparisonRemoved(item: WordComparisonHistoryItem) {
  wordComparison.value?.forgetSaved(item.id)
  void load()
}
const auth = useAuthStore()
const { projectId, project, report, reportId, reports, reportLoading, reportsLoading, repositories, repositoryId, repositoriesLoading, writeBusy, reloadReports } = useIntegrationContext()
const items = ref<WeeklyReport[]>([]), total = ref(0), loading = ref(false)
const title = ref(''), summary = ref(''), file = shallowRef<File | null>(null)
const week = currentWeek(), weekStart = ref(week.start), weekEnd = ref(week.end)
const error = ref(''), message = ref(''), fileInput = ref<HTMLInputElement>()
const sourceFile = shallowRef<File | null>(null), selectedSubmission = ref<WeeklyReport | null>(null)
const fileLoading = ref(false), downloadId = ref(''), deletingId = ref(''), comparisonBusy = ref(false)
const selectedGitReport = computed(() => reports.value.find(r => r.id === reportId.value))
const isStudent = computed(() => auth.role === 'Student')
const isLecturer = computed(() => auth.role === 'Lecturer')
let disposed = false, listRequest: AbortController | undefined, fileRequest: AbortController | undefined
const failure = (e: unknown) => e instanceof Error ? e.message : 'Không xử lý được báo cáo tuần.'
const datesValid = computed(() => {
  const first = Date.parse(weekStart.value + 'T00:00:00Z'), last = Date.parse(weekEnd.value + 'T00:00:00Z')
  return Number.isFinite(first) && Number.isFinite(last) && last >= first && last - first <= 6 * 86400000
})
const valid = computed(() => !!projectId.value && !!file.value && title.value.trim().length > 0 && title.value.trim().length <= 200 &&
  summary.value.length <= 4000 && datesValid.value && /\.docx$/i.test(file.value.name) && file.value.size > 0 && file.value.size <= systemPreferences.weeklyReportMaxMb * 1024 * 1024)
function date(value: string) { return value.split('T')[0]!.split('-').reverse().join('/') }
function time(value: string) { return new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short', timeStyle: 'short', hour12: false }).format(new Date(value)) }
function selectFile(event: Event) {
  file.value = (event.target as HTMLInputElement).files?.item(0) ?? null
  error.value = ''; message.value = ''
  if (file.value && (!/\.docx$/i.test(file.value.name) || !file.value.size || file.value.size > systemPreferences.weeklyReportMaxMb * 1024 * 1024)) {
    error.value = `Chọn file Word .docx có nội dung, tối đa ${systemPreferences.weeklyReportMaxMb} MB.`; file.value = null; return
  }
  if (file.value && !title.value.trim()) title.value = file.value.name.replace(/\.docx$/i, '').slice(0, 200)
}
async function load() {
  listRequest?.abort()
  const id = projectId.value
  if (!id) { items.value = []; total.value = 0; return }
  const request = new AbortController(); listRequest = request; loading.value = true
  try {
    const result = await weeklyReportsApi.list(id, request.signal)
    if (disposed || request.signal.aborted || projectId.value !== id) return
    items.value = result.items; total.value = result.total
    void focusNotifiedReport()
  } catch (e) { if (!disposed && !request.signal.aborted) error.value = failure(e) }
  finally { if (!disposed && listRequest === request) loading.value = false }
}
async function submit() {
  if (!isStudent.value || !valid.value || !file.value || writeBusy.value) return
  const id = projectId.value
  writeBusy.value = true; error.value = ''; message.value = ''
  try {
    await refreshPreferences(true)
    if(disposed||projectId.value!==id)return
    if(!valid.value)throw new Error(`Kiểm tra thông tin báo cáo; file Word tối đa ${systemPreferences.weeklyReportMaxMb} MB.`)
    await weeklyReportsApi.submit(id, { title: title.value.trim(), weekStart: weekStart.value, weekEnd: weekEnd.value,
      summary: summary.value.trim(), gitProgressRunId: selectedGitReport.value?.id }, file.value)
    if (disposed || projectId.value !== id) return
    file.value = null; title.value = ''; summary.value = ''; if (fileInput.value) fileInput.value.value = ''
    message.value = 'Đã nộp và lưu báo cáo tuần. Giảng viên có thể tải file và đối chiếu với Git.'
    await load()
  } catch (e) { if (!disposed && projectId.value === id) error.value = failure(e) }
  finally { writeBusy.value = false }
}
async function remove(item: WeeklyReport) {
  if (!item.canDelete || deletingId.value || writeBusy.value || selectedSubmission.value?.id === item.id && comparisonBusy.value) return
  const note = item.hasComparison ? '\nLịch sử đối chiếu đã lưu vẫn được giữ lại.' : ''
  if (!window.confirm(`Xóa bản nộp “${item.fileName}”? File Word này sẽ không còn trong danh sách báo cáo đã nộp.${note}`)) return
  const project = projectId.value; deletingId.value = item.id; error.value = ''; message.value = ''
  try {
    await weeklyReportsApi.remove(item.id)
    if (disposed || projectId.value !== project) return
    if (selectedSubmission.value?.id === item.id) {
      fileRequest?.abort(); selectedSubmission.value = null; sourceFile.value = null; fileLoading.value = false
    }
    historyRefresh.value++; message.value = 'Đã xóa bản nộp Word.' + (item.hasComparison ? ' Lịch sử đối chiếu được giữ nguyên.' : '')
    await load()
  } catch (e) {
    if (!disposed && projectId.value === project) { error.value = failure(e); await load() }
  } finally { if (!disposed) deletingId.value = '' }
}
async function download(item: WeeklyReport) {
  if (downloadId.value) return
  const project = projectId.value; downloadId.value = item.id; error.value = ''
  try {
    const blob = await weeklyReportsApi.file(item.id)
    if (disposed || projectId.value !== project) return
    const url = URL.createObjectURL(blob), anchor = document.createElement('a')
    anchor.href = url; anchor.download = item.fileName; document.body.append(anchor); anchor.click(); anchor.remove()
    setTimeout(() => URL.revokeObjectURL(url), 1000)
  } catch (e) { if (!disposed && projectId.value === project) error.value = failure(e) }
  finally { if (!disposed) downloadId.value = '' }
}
async function chooseForComparison(item: WeeklyReport) {
  if (!isLecturer.value) return
  fileRequest?.abort()
  const request = new AbortController(), project = projectId.value; fileRequest = request
  fileLoading.value = true; error.value = ''; sourceFile.value = null; selectedSubmission.value = null
  try {
    const blob = await weeklyReportsApi.file(item.id, request.signal)
    if (disposed || request.signal.aborted || projectId.value !== project) return
    sourceFile.value = new File([blob], item.fileName, { type: blob.type })
    selectedSubmission.value = item
    showTab('weekly')
  } catch (e) { if (!disposed && !request.signal.aborted) error.value = failure(e) }
  finally { if (!disposed && fileRequest === request) fileLoading.value = false }
}
async function focusNotifiedReport() {
  if (!isHistory.value || typeof route.query.weeklyReportId !== 'string') return
  await nextTick()
  if (items.value.some(item => item.id === route.query.weeklyReportId))
    document.getElementById('weekly-report-' + route.query.weeklyReportId)?.scrollIntoView({ block: 'center' })
}
watch(() => [route.query.weeklyReportId, props.section], () => { void focusNotifiedReport() })
watch(projectId, () => {
  fileRequest?.abort(); sourceFile.value = null; selectedSubmission.value = null; file.value = null
  comparisonBusy.value = false; title.value = ''; summary.value = ''; error.value = ''; message.value = ''; items.value = []; total.value = 0
  if (fileInput.value) fileInput.value.value = ''
  void load()
})
onMounted(()=>{void refreshPreferences();void load()})
onUnmounted(() => { disposed = true; listRequest?.abort(); fileRequest?.abort() })

const { listQuery, canSearch, filterList } = useListSearch(true)
</script>

<template>
  <div class="weekly-reports">
    <p v-if="error" class="weekly-error" role="alert">{{ error }}</p>
    <p v-if="message" class="weekly-success" role="status">{{ message }}
      <button v-if="!isHistory" type="button" @click="showTab('history')">Xem lịch sử</button></p>
    <section v-if="isStudent" v-show="!isHistory" class="weekly-card">
      <h3>Nộp báo cáo tuần</h3>
      <p class="hint">Nộp file Word để giảng viên xem và đối chiếu. Mỗi lần nộp được lưu thành một bản mới trong lịch sử.</p>
      <WeeklyReportStudentGuide />
      <p v-if="!project" class="hint">Bạn vẫn có thể tải mẫu và đọc hướng dẫn. Khi có Project được phụ trách, biểu mẫu nộp báo cáo sẽ hiện tại đây.</p>
      <form v-if="project" class="weekly-form" @submit.prevent="submit">
        <label class="wide">Tên báo cáo<input v-model="title" required maxlength="200" placeholder="Ví dụ: Báo cáo tuần 3 – Tích hợp GitHub" :disabled="writeBusy"></label>
        <label>Từ ngày<input v-model="weekStart" type="date" required :disabled="writeBusy"></label>
        <label>Đến ngày<input v-model="weekEnd" type="date" required :min="weekStart" :disabled="writeBusy"></label>
        <p v-if="!datesValid" class="weekly-error wide">Khoảng báo cáo cần từ 1 đến 7 ngày, ngày kết thúc không trước ngày bắt đầu.</p>
        <p v-if="preferencesError" class="wide muted" role="status">{{preferencesError}}</p>
        <label class="wide upload-box">Báo cáo Word (.docx, tối đa {{systemPreferences.weeklyReportMaxMb}} MB)
          <input ref="fileInput" type="file" required accept=".docx,application/vnd.openxmlformats-officedocument.wordprocessingml.document" :disabled="writeBusy" @change="selectFile">
          <small v-if="file">{{ file.name }} · {{ (file.size / 1024).toFixed(0) }} KB</small>
        </label>
        <label class="wide">Ghi chú (tùy chọn)<textarea v-model="summary" rows="3" maxlength="4000" :disabled="writeBusy" placeholder="Nội dung đã làm, khó khăn hoặc điều cần giảng viên xem thêm" /></label>
        <p class="hint wide">Báo cáo Git tham chiếu: <strong v-if="selectedGitReport">{{ selectedGitReport.baseSha.slice(0, 8) }} → {{ selectedGitReport.headSha.slice(0, 8) }}</strong><span v-else>Chưa chọn; vẫn có thể nộp Word.</span>

        </p>
        <div class="wide"><button type="submit" class="primary" :disabled="writeBusy || !valid">{{ writeBusy ? 'Đang lưu báo cáo…' : 'Nộp báo cáo tuần' }}</button></div>
      </form>
    </section>
    <section v-show="isHistory" class="weekly-card"><ListSearch v-if="canSearch" v-model="listQuery" :items="items" label="Tìm kiếm báo cáo đã nộp" />
      <div class="section-heading"><h3>Bản Word sinh viên đã nộp <span class="iw-count">{{ total }}</span></h3><button type="button" :disabled="loading || !projectId" @click="load">Làm mới</button></div>
      <p v-if="loading" role="status">Đang tải báo cáo tuần…</p>
      <div v-else-if="!items.length" class="iw-empty"><strong>Chưa có bản nộp từ sinh viên.</strong><p class="hint">File chọn để đối chiếu không tự trở thành bản nộp.</p></div>
      <p v-if="isStudent" class="hint">Bạn chỉ được xóa bản Word của mình chưa có kết quả đối chiếu đã lưu.</p>
      <p v-if="total > items.length" class="hint">Hiển thị {{ items.length }} bản nộp mới nhất trong {{ total }} bản.</p>
      <article v-for="item in filterList(items)" :key="item.id" :id="'weekly-report-' + item.id" class="weekly-entry" :class="{ selected: selectedSubmission?.id === item.id, 'from-notification': route.query.weeklyReportId === item.id }">
        <div><h4>{{ item.title }}</h4><p class="hint">{{ date(item.weekStart) }} – {{ date(item.weekEnd) }} · Nộp lúc {{ time(item.createdAt) }}</p>
          <p v-if="item.summary" class="summary">{{ item.summary }}</p><p class="hint">{{ item.fileName }} · {{ (item.fileSize / 1024).toFixed(0) }} KB</p></div>
        <div class="entry-actions"><p v-if="item.lastComparisonScore != null" class="hint">Đối chiếu gần nhất: <strong>{{ item.lastComparisonScore }}%</strong><span v-if="item.lastComparedAt"> · {{ time(item.lastComparedAt) }}</span></p>
          <button v-if="item.lastComparisonId" type="button" @click="historyView?.open(item.lastComparisonId)">Xem % đã lưu</button><button type="button" :disabled="!!downloadId || deletingId === item.id" @click="download(item)">{{ downloadId === item.id ? 'Đang tải…' : 'Tải Word' }}</button>
          <button v-if="isLecturer" type="button" class="primary" :disabled="fileLoading || !!deletingId" @click="chooseForComparison(item)">{{ selectedSubmission?.id === item.id ? 'Đã chọn đối chiếu' : 'Xem và đối chiếu' }}</button>
          <button v-if="item.canDelete" type="button" class="danger" :disabled="!!deletingId || writeBusy || selectedSubmission?.id === item.id && comparisonBusy" @click="remove(item)">{{ deletingId === item.id ? 'Đang xóa…' : 'Xóa bản Word' }}</button></div>
      </article>
    </section>
    <section v-if="!isStudent && !isLecturer" v-show="!isHistory" class="weekly-card">
      <h3>Báo cáo tuần</h3><p class="hint">Xem bản Word sinh viên đã nộp và các kết quả đối chiếu trong tab Lịch sử.</p>
      <button type="button" @click="showTab('history')">Xem lịch sử báo cáo</button>
    </section>
    <section v-if="isLecturer" v-show="!isHistory" class="weekly-card comparison">
      <GitProgressWordComparison :key="projectId" ref="wordComparison" :report="report" :source-file="sourceFile" :weekly-report-id="selectedSubmission?.id"
        @choose-submission="showTab('history')" @clear-source="sourceFile = null; selectedSubmission = null" @saved="comparisonSaved" @notes-saved="historyRefresh++" @busy-change="comparisonBusy = $event">
      <template #git-source>
      <p v-if="reportLoading" role="status">Đang tải báo cáo Git…</p>
      <div class="comparison-git-source">
        <label class="weekly-field">Repository GitHub
          <select aria-label="Repository GitHub dùng đối chiếu Word" v-model="repositoryId" :disabled="repositoriesLoading || comparisonBusy || fileLoading || writeBusy">
            <option v-if="!repositories.length" value="">Chưa có repository</option>
            <option v-for="repository in repositories" :key="repository.id" :value="repository.id">{{ repository.repositoryUrl }}</option>
          </select>
        </label>
        <label class="weekly-field">Cặp commit dùng đối chiếu Word
          <select aria-label="Cặp commit dùng đối chiếu Word" v-model="reportId" :disabled="reportsLoading || reportLoading || comparisonBusy || fileLoading || writeBusy">
            <option v-if="!reports.length" value="">Chưa có báo cáo Git đã lưu</option>
            <option v-for="item in reports" :key="item.id" :value="item.id">{{ item.baseSha.slice(0, 8) }} → {{ item.headSha.slice(0, 8) }} · {{ time(item.completedAt || item.createdAt) }}{{ item.partialCoverage ? ' · Phạm vi chưa đầy đủ' : '' }}</option>
          </select>
        </label>
        <button type="button" :disabled="reportsLoading || reportLoading || comparisonBusy || writeBusy" @click="reloadReports">Làm mới cặp commit</button>
      </div>
      <p v-if="report" class="hint">Nguồn Git dùng đối chiếu: <strong>{{ report.baseSha.slice(0, 8) }} → {{ report.headSha.slice(0, 8) }}</strong>. Đổi cặp sẽ giữ file Word và xóa kết quả đang xem để đối chiếu lại.</p>
      <p v-else class="hint">Đồ án chưa có báo cáo Git hoàn tất được chọn. Bạn vẫn xem được lịch sử và tải Word.</p>
      <RouterLink :to="{ path: '/ai-analysis', query: { projectId, repositoryId, runId: reportId, tab: 'analysis' } }">Xem chi tiết báo cáo Git</RouterLink>
      <p v-if="fileLoading" role="status">Đang mở file Word của sinh viên…</p>
      </template></GitProgressWordComparison>
    </section>
    <WordComparisonHistoryView v-show="isHistory" ref="historyView" :project-id="projectId" :refresh-key="historyRefresh" :blocked="comparisonBusy || !!deletingId" @removed="comparisonRemoved" />
    <p class="hint">Nộp Word hoặc đối chiếu báo cáo không tự xác nhận hoàn thành và không tự cộng điểm Milestone.</p>
  </div>
</template>

<style scoped>
.comparison-git-source { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1.2fr) auto; gap: .8rem; align-items: end; margin: 1rem 0; }
.comparison-git-source label { display: grid; gap: .45rem; min-width: 0; }
.comparison-git-source select { width: 100%; min-width: 0; padding: .65rem; border: 1px solid #cbd5e1; border-radius: 8px; }
@media (max-width: 800px) { .comparison-git-source { grid-template-columns: minmax(0, 1fr); } }
.weekly-reports { display: grid; gap: 1.25rem; min-width: 0; }
.weekly-card { border: 1px solid #e1e7f0; border-radius: 12px; padding: 1.25rem; background: #fff; min-width: 0; }
h3 { margin: 0 0 .6rem; color: #25354d; } h4 { margin: 0 0 .4rem; color: #25354d; }
.hint { color: #718096; font-size: .85rem; line-height: 1.6; margin: .4rem 0; overflow-wrap: anywhere; }
.hint a { margin-left: .5rem; color: #2452b8; }
.weekly-form { display: grid; grid-template-columns: 1fr 1fr; gap: 1rem; margin-top: 1rem; }
.weekly-form label { display: grid; gap: .5rem; font-size: .85rem; font-weight: 600; color: #42526b; min-width: 0; }
.wide { grid-column: 1 / -1; }
input, textarea { width: 100%; min-width: 0; box-sizing: border-box; border: 1px solid #cfd9e7; border-radius: 7px; padding: .65rem .75rem; background: #fff; color: #1e293b; font: inherit; }
.upload-box { padding: 1rem; border: 1px dashed #aac0e1; border-radius: 8px; background: #f8faff; }
.upload-box input { border: 0; padding: .3rem 0; background: transparent; }
button { border: 1px solid #cfd9e7; padding: .6rem .85rem; border-radius: 7px; background: #fff; font: inherit; color: #365079; cursor: pointer; }
button.danger { color: #b91c1c; border-color: #fecaca; }
button.primary { background: #2452b8; border-color: #2452b8; color: #fff; }
button:disabled { opacity: .55; cursor: default; }
button:focus-visible, input:focus-visible, textarea:focus-visible { outline: 3px solid #93b4fb; outline-offset: 2px; }
.section-heading { display: flex; align-items: center; justify-content: space-between; gap: 1rem; }
.section-heading span { color: #718096; font-weight: 400; }
.weekly-entry { display: flex; justify-content: space-between; align-items: start; flex-wrap: wrap; gap: 1rem; padding: 1rem 0; border-top: 1px solid #edf1f6; }
.weekly-entry > div:first-child { flex: 1; min-width: 200px; overflow-wrap: anywhere; }
.entry-actions { display: flex; flex-wrap: wrap; gap: .5rem; }
.weekly-entry.from-notification { outline:2px solid #93b4fb; outline-offset:3px; border-radius:8px; }
.weekly-entry.selected { border-radius: 8px; background: #f3f7ff; padding: 1rem .75rem; }
.summary { white-space: pre-wrap; font-size: .9rem; color: #42526b; }
.weekly-error { color: #b91c1c; background: #fff1f2; border-radius: 7px; padding: .75rem; }
.weekly-success { color: #166534; background: #f0fdf4; border-radius: 7px; padding: .75rem; }
.selected-report { padding: .7rem; background: #eff6ff; border-radius: 7px; color: #274876; }
.selected-report button { margin-left: .6rem; padding: .3rem .5rem; }
.comparison :deep(.word-panel) { margin-top: 1rem; }
@media (max-width: 600px) { .weekly-form { grid-template-columns: minmax(0, 1fr); } .weekly-card { padding: 1rem; } }
</style>
