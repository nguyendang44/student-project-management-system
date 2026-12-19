<script setup lang="ts">
import { incompleteGit, WORD_GIT_SCOPE_WARNING } from '../features/gitProgress/gitProgress.coverage'
import { nextTick, computed, onUnmounted, ref, watch } from 'vue'
import { gitProgressApi, type GitProgressRun, type WordComparisonResult, type WordFunctionSelection } from '../features/gitProgress/gitProgress.api'
import WordComparisonLecturerNote from './WordComparisonLecturerNote.vue'
import WordComparisonResultView from './WordComparisonResultView.vue'
import { wordComparisonHistoryApi, type SavedWordComparison } from '../features/integration/wordComparisonHistory.api'
import { compareFunctions, validateWordFunctions, WORD_FILE_BYTES } from '../features/gitProgress/gitProgress.wordComparison'
const props = defineProps<{ report: GitProgressRun | null; sourceFile?: File | null; weeklyReportId?: string }>()
const emit = defineEmits<{ saved: [SavedWordComparison]; 'busy-change': [boolean]; 'choose-submission': []; 'clear-source': []; 'notes-saved': [] }>()
const localInput = ref<HTMLInputElement>()
const noteSaving = ref(false)
async function chooseAnother() {
  if (busy.value || saving.value || noteSaving.value) return
  if (props.sourceFile) { emit('clear-source'); await nextTick() }
  localInput.value?.click()
}
const resultSelection = ref<WordFunctionSelection | null>(null)
const saved = ref<SavedWordComparison | null>(null), saving = ref(false), saveError = ref('')
const pendingSave = ref<{ selectionToken: string; receipts: string[] } | null>(null)
let generation = 0
const file = ref<File | null>(null), automatic = ref<WordFunctionSelection | null>(null)
const result = ref<WordComparisonResult | null>(null), error = ref('')
const phase = ref<'idle' | 'identifying' | 'comparing' | 'done' | 'failed' | 'cancelled'>('idle')
const completed = ref(0), total = ref(0)
const busy = computed(() => phase.value === 'identifying' || phase.value === 'comparing')
watch(() => busy.value || saving.value || noteSaving.value, value => emit('busy-change', value), { immediate: true, flush: 'sync' })
const selected = computed(() => props.report?.status === 'COMPLETED' ? props.report : null)
const progressPercent = computed(() => total.value ? Math.floor(completed.value * 100 / total.value) : 0)
const warnings = computed(() => (automatic.value?.document.warnings ?? []).filter(w => typeof w === 'string' && w.trim()))
let activeRequest: AbortController | undefined
function cancel() {
  activeRequest?.abort(); activeRequest = undefined
  if (busy.value) phase.value = 'cancelled'
}
function clear() {
  cancel(); file.value = null; automatic.value = null; result.value = null; error.value = ''
  generation++; saved.value = null; saving.value = false; saveError.value = ''; pendingSave.value = null; resultSelection.value = null
  phase.value = 'idle'; completed.value = 0; total.value = 0
}
function selectFile(event: Event) {
  const value = (event.target as HTMLInputElement).files?.item(0) ?? null
  ;(event.target as HTMLInputElement).value = ''
  clear(); if (value && (!/\.docx$/i.test(value.name) || !value.size || value.size > WORD_FILE_BYTES)) { error.value = 'Chọn file Word .docx có nội dung, tối đa 10 MB.'; return }
  file.value = value
}
async function compareWholeWord() {
  if (!selected.value || !file.value || busy.value || saving.value || noteSaving.value) return
  if (!/\.docx$/i.test(file.value.name) || !file.value.size || file.value.size > WORD_FILE_BYTES) {
    error.value = 'Chọn file Word .docx có nội dung, tối đa 10 MB.'; return
  }
  const request = new AbortController(), reportId = selected.value.id
  saved.value = null; saveError.value = ''; pendingSave.value = null
  activeRequest = request; phase.value = 'identifying'; error.value = ''; automatic.value = null
  completed.value = 0; total.value = 0
  try {
    const recognized = validateWordFunctions(await gitProgressApi.identifyWord(reportId, file.value, request.signal, props.weeklyReportId))
    if (request.signal.aborted || selected.value?.id !== reportId) return
    if (!recognized.selectionToken || !recognized.comparisonId) throw new Error('Cần cập nhật backend để lưu lịch sử đối chiếu.')
    automatic.value = recognized; total.value = recognized.functions.length; phase.value = 'comparing'
    const comparison = await compareFunctions(recognized,
      (functions, signal) => gitProgressApi.compareWordFunctions(reportId, functions, signal, recognized.selectionToken!), request.signal,
      count => { if (!request.signal.aborted && selected.value?.id === reportId) completed.value = count })
    if (request.signal.aborted || selected.value?.id !== reportId) return
    result.value = { ...comparison, gitCoverageWarning: incompleteGit(selected.value) ? WORD_GIT_SCOPE_WARNING : null }; resultSelection.value = recognized; phase.value = 'done'
    if (comparison.proofs?.length !== recognized.functions.length) { saveError.value = 'Kết quả thiếu chứng thực để lưu; hãy cập nhật backend và đối chiếu lại.'; return }
    pendingSave.value = { selectionToken: recognized.selectionToken, receipts: comparison.proofs }; await saveCompleted()
  } catch (exception) {
    if (!request.signal.aborted) { phase.value = 'failed'; error.value = exception instanceof Error ? exception.message : 'Chưa đối chiếu xong. Chưa tính tỷ lệ mới.' }
  } finally { if (activeRequest === request) activeRequest = undefined }
}
async function saveCompleted() {
  if (!pendingSave.value || saving.value) return
  const current = generation, payload = pendingSave.value
  saving.value = true; saveError.value = ''
  try {
    const snapshot = await wordComparisonHistoryApi.save(payload.selectionToken, payload.receipts)
    if (generation !== current) return
    saved.value = snapshot; pendingSave.value = null; emit('saved', snapshot)
  } catch (e) {
    if (generation === current) saveError.value = e instanceof Error ? e.message : 'Chưa xác nhận lưu kết quả. Kiểm tra lịch sử hoặc bấm lưu lại.'
  } finally { if (generation === current) saving.value = false }
}
function savedTime(value: string) { return new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short', timeStyle: 'short', hour12: false }).format(new Date(value)) }
function originalItems(id: number) {
  const ids = new Set(automatic.value?.functions.find(f => f.id === id)?.sourceIds ?? [])
  return automatic.value?.document.items.filter(i => ids.has(i.id)) ?? []
}
function forgetSaved(id: string) {
  if (saved.value?.id !== id && automatic.value?.comparisonId !== id) return
  // Do not keep an on-screen "Đã lưu" result after its snapshot was deleted.
  // Retain the selected Word so a new comparison can be requested explicitly.
  cancel(); generation++; saved.value = null; pendingSave.value = null; saving.value = false
  automatic.value = null; result.value = null; resultSelection.value = null
  saveError.value = ''; error.value = ''; completed.value = 0; total.value = 0; phase.value = 'idle'
}
defineExpose({ forgetSaved })
watch(() => props.sourceFile, () => { clear(); file.value = props.sourceFile ?? null }, { flush: 'sync', immediate: true })
watch(() => selected.value?.id, () => {
  const retained = file.value
  clear(); file.value = props.sourceFile ?? retained
}, { flush: 'sync' })
onUnmounted(() => { generation++; cancel(); emit('busy-change', false) })
</script>

<template>
  <section class="word-panel" aria-labelledby="word-heading">
    <div class="iw-heading"><div><h3 id="word-heading">Đối chiếu báo cáo Word</h3><p class="word-hint">Chọn file Word và nguồn Git để kiểm tra bằng chứng.</p></div><ol class="iw-word-steps" aria-label="Các bước đối chiếu"><li :class="{ active: !file }"><b>1</b> Chọn Word</li><li :class="{ active: !!file && !selected }"><b>2</b> Chọn báo cáo Git</li><li :class="{ active: !!file && !!selected }"><b>3</b> Đối chiếu</li></ol></div>
    <p v-if="selected && incompleteGit(report)" role="status" class="word-scope-warning">{{ WORD_GIT_SCOPE_WARNING }}</p>
    <p v-if="!report" class="word-hint">Chọn báo cáo Git đã lưu để đối chiếu. Bạn có thể chọn Word trước.</p>
    <p v-else-if="!selected" class="word-hint">Báo cáo Git đang chờ hoặc đang chạy. Hãy đợi lượt xử lý kết thúc để đối chiếu.</p>
    <form class="word-form iw-compare-form" @submit.prevent="compareWholeWord">
      <div class="iw-word-source"><span class="iw-word-icon" aria-hidden="true">W</span><div class="iw-file-meta"><strong>{{ file?.name || 'Chưa chọn báo cáo Word' }}</strong><span class="iw-source-badge">{{ weeklyReportId ? 'Bản nộp của sinh viên' : 'File chọn để đối chiếu' }}</span><small>{{ file ? `${(file.size / 1024).toFixed(0)} KB` : '.docx · tối đa 10 MB' }}</small></div>
        <input v-if="!sourceFile" ref="localInput" type="file" class="iw-native-file" aria-label="Chọn báo cáo Word để đối chiếu" accept=".docx,application/vnd.openxmlformats-officedocument.wordprocessingml.document" :disabled="busy || saving || noteSaving" @change="selectFile" />
        <div class="iw-actions"><button type="button" :disabled="busy || saving || noteSaving" @click="chooseAnother">{{ file ? 'Chọn file khác' : 'Chọn Word' }}</button><button type="button" :disabled="busy || saving || noteSaving" @click="emit('choose-submission')">Chọn từ bản nộp</button></div>
      </div>
      <slot name="git-source" />
      <p v-if="selected" class="word-hint iw-current-git"><span class="iw-state" :class="{ incomplete: incompleteGit(report) }">{{ incompleteGit(report) ? 'Phạm vi Git chưa đầy đủ' : 'Phân tích Git đã hoàn tất' }}</span>{{ selected.baseSha.slice(0, 8) }} → {{ selected.headSha.slice(0, 8) }}</p>
      <button type="submit" class="word-submit" :disabled="!selected || !file || busy || saving || noteSaving">{{ phase === 'identifying' ? 'AI đang đọc Word…' : 'Đối chiếu Word với Git' }}</button>
    </form>
    <p class="word-hint">Hỗ trợ nhiều mục, danh sách, bảng nhiều dòng và đoạn dài. Ảnh/sơ đồ chưa được đọc bằng OCR.
      <span v-if="sourceFile">Đang đọc file đã nộp theo tuần; đối chiếu không thay đổi bản nộp.</span>
      <span v-else>File chọn ở đây chỉ dùng cho lượt đối chiếu. Sinh viên dùng biểu mẫu Nộp báo cáo tuần để lưu file cho giảng viên.</span>
    </p>
    <p v-if="error" role="alert" class="word-error">{{ error }} <span v-if="result">Kết quả lượt trước được giữ lại.</span></p>
    <details class="iw-disclosure"><summary>Hướng dẫn đối chiếu và cách tính tỷ lệ</summary>    <p class="word-hint">Mỗi chức năng nên là một mục lớn (Heading 1) trong Word. Đặt phần bổ sung/thay đổi nhỏ thành một mục riêng; Input, Output và quy trình nằm bên trong mục đó.</p>
    <p class="word-hint">AI đọc toàn bộ phần văn bản và bảng được hỗ trợ, xác định các công việc rồi đối chiếu bằng chứng Git. Giữ các chức năng chính và nhóm thay đổi nhỏ; Input, Output và quy trình là mô tả chung, không chấm từng câu hoặc từng bước.</p>
    </details>
    <p v-if="automatic" class="word-success">AI đọc {{ automatic.readItems }} mục, tổng hợp {{ automatic.workItems }} ý công việc thành {{ automatic.functions.filter(f => f.kind !== 'support').length }} chức năng<span v-if="automatic.functions.some(f => f.kind === 'support')"> và {{ automatic.functions.filter(f => f.kind === 'support').length }} nhóm bổ sung/thay đổi nhỏ</span>; tách riêng {{ automatic.planItems }} mục kế hoạch và {{ automatic.contextItems }} mục ngữ cảnh.</p>
    <ul v-if="warnings.length" class="word-hint"><li v-for="warning in warnings" :key="warning">{{ warning }}</li></ul>
    <section v-if="automatic && (!result || busy)">
      <h4>Các nhóm công việc sinh viên báo cáo</h4>
      <ol><li v-for="f in automatic.functions" :key="f.id"><strong>{{ f.title }}</strong>
        <details><summary>Xem nội dung Word gốc ({{ f.sourceIds.length }} mục)</summary>
          <p v-for="i in originalItems(f.id)" :key="i.id"><small>{{ i.section }} · {{ i.location }}</small><br>{{ i.text }}</p>
        </details>
      </li></ol>
    </section>
    <div v-if="busy" class="word-status" role="status" aria-live="polite">
      <template v-if="phase === 'identifying'"><strong>Bước 1/2 · AI đang đọc Word và tổng hợp chức năng…</strong><p>Đang phân biệt nội dung đã làm, kế hoạch và ngữ cảnh. Tài liệu dài được chia thành nhiều lượt đọc; chưa tính tỷ lệ ở bước này.</p></template>
      <template v-else>
        <strong>Bước 2/2 · Đang đối chiếu {{ completed }}/{{ total }} nhóm công việc · {{ progressPercent }}%</strong>
        <progress :value="completed" :max="total" :aria-label="`Đã đối chiếu ${completed} trên ${total} chức năng`" />
        <p>AI đối chiếu toàn bộ mô tả của từng chức năng/nhóm bổ sung với báo cáo Git. Lượt trả thiếu có thể được thử lại; chưa tính tỷ lệ cuối khi chưa xử lý đủ.</p>
      </template>
      <button type="button" @click="cancel">Dừng đối chiếu</button>
    </div>
    <p v-if="phase === 'cancelled'" role="status">Đã dừng. Chưa tính tỷ lệ mới.<span v-if="result"> Kết quả lượt trước được giữ lại.</span></p>
    <p v-if="saving" role="status">Đã đối chiếu xong · Đang lưu kết quả…</p>
    <p v-if="saved" class="word-success" role="status">Đã lưu {{ saved.score }}% · {{ savedTime(saved.completedAt) }}. Có thể mở lại trong Lịch sử đối chiếu.</p>
    <div v-if="saveError" role="alert" class="word-error"><p>Chưa xác nhận lưu kết quả: {{ saveError }}</p>
      <button v-if="pendingSave" type="button" :disabled="saving" @click="saveCompleted">Lưu lại kết quả</button>
    </div>
    <section v-if="result" aria-live="polite">
      <p v-if="phase !== 'done'" class="word-hint">Kết quả lượt đối chiếu trước; lượt mới chưa được tính vào tỷ lệ này.</p>
      <p v-else class="word-success">Đã đối chiếu xong {{ result.items.length }} nhóm công việc.</p>
      <WordComparisonResultView :result="result" :selection="resultSelection" />
      <WordComparisonLecturerNote v-if="saved && selected" :comparison-id="saved.id" :project-id="selected.projectId" :blocked="busy || saving" @busy="noteSaving = $event" @saved="emit('notes-saved')" />
    </section>
  </section>
</template>

<style scoped>
.word-panel { border: 1px solid #cbd5e1; border-radius: 12px; padding: 1rem; min-width: 0; }
h3 { margin: 0 0 .75rem; } h4 { margin: 1rem 0 .5rem; }
.word-form, .word-actions { display: flex; flex-wrap: wrap; align-items: center; gap: .6rem; margin: 1rem 0; }
.word-field { display: grid; gap: .35rem; min-width: 0; } .word-field input { max-width: 100%; }
button, select { border: 1px solid #cbd5e1; padding: .5rem .7rem; border-radius: 6px; font: inherit; background: var(--surface, #fff); color: inherit; cursor: pointer; }
button:disabled { opacity: .5; cursor: default; } button:focus-visible, textarea:focus-visible, select:focus-visible { outline: 2px solid #2563eb; outline-offset: 2px; }
.word-submit { background: #1d4ed8; color: #fff; border-color: #1d4ed8; }
.word-scope-warning { padding: .75rem; color: #854d0e; background: #fffbeb; border: 1px solid #fde68a; border-radius: 8px; }
.word-error { color: #b91c1c; } .word-hint, small { color: var(--text-muted, #475569); overflow-wrap: anywhere; font-size: .85rem; line-height: 1.6; }
.word-notes { margin: .7rem 0; font-size: .9rem; } summary { cursor: pointer; }
.word-status { padding: .8rem; margin-top: 1rem; border-radius: 8px; background: #eff6ff; color: #1e3a8a; font-size: .9rem; } progress { display: block; width: 100%; margin-top: .7rem; }
.word-success { color: #166534; } .word-results { padding-left: 1.5rem; }
.word-results .full > strong { color: #166534; } .word-results .partial > strong { color: #854d0e; } .word-results .missing > strong { color: #991b1b; }
.word-results li { padding: .7rem 0; border-top: 1px solid #cbd5e1; } .word-results small { display: block; } .word-results p { white-space: pre-wrap; overflow-wrap: anywhere; }
.word-results pre { white-space: pre-wrap; overflow-wrap: anywhere; background: rgba(100,116,139,.09); padding: .7rem; }
</style>
