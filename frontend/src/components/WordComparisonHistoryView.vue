<script setup lang="ts">
import ListSearch from './ListSearch.vue'
import { useListSearch } from '../composables/useListSearch'
import { computed, onUnmounted, ref, watch } from 'vue'
import WordComparisonLecturerNote from './WordComparisonLecturerNote.vue'
import { wordComparisonNotesApi, wordSourceLabel, type WordComparisonAnnotation, wordComparisonHistoryApi, type WordComparisonHistoryItem, type WordComparisonHistoryDetail } from '../features/integration/wordComparisonHistory.api'
import { useAuthStore } from '../stores/auth'
import WordComparisonResultView from './WordComparisonResultView.vue'
const props = defineProps<{ projectId: string; refreshKey?: number; blocked?: boolean }>()
const emit = defineEmits<{ removed: [WordComparisonHistoryItem] }>()
const auth = useAuthStore()
const canManage = computed(() => auth.role === 'Lecturer' || auth.role === 'Admin')
const annotations = ref<Record<string, WordComparisonAnnotation>>({})
const notesAvailable = ref(true), noteSaving = ref(false)
const sourceFilter = ref('all'), repositoryFilter = ref('all'), page = ref(1)
const sourceKind = (item: WordComparisonHistoryItem) => item.weeklyReportId ? 'submitted' : annotations.value[item.id]?.sourceKind ?? 'unknown'
const repositoryOptions = computed(() => [...new Map(items.value.filter(x => x.repositoryId).map(x => [x.repositoryId!, { id: x.repositoryId!, label: x.repositoryUrl || x.repositoryId! }])).values()])
const filtered = computed(() => filterList(items.value).filter(item => (sourceFilter.value === 'all' || sourceKind(item) === sourceFilter.value) && (repositoryFilter.value === 'all' || item.repositoryId === repositoryFilter.value)))
const pages = computed(() => Math.max(1, Math.ceil(filtered.value.length / 10)))
const paged = computed(() => filtered.value.slice((page.value - 1) * 10, page.value * 10))
const deletingId = ref(''), message = ref('')
const editingId = ref(''), draftTitle = ref(''), renaming = ref(false)
let disposed = false
const items = ref<WordComparisonHistoryItem[]>([]), total = ref(0), loading = ref(false), opening = ref(false)
const detail = ref<WordComparisonHistoryDetail | null>(null), error = ref('')
let listRequest: AbortController | undefined, detailRequest: AbortController | undefined
function time(value: string) { return new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short', timeStyle: 'short', hour12: false }).format(new Date(value)) }
async function load() {
  listRequest?.abort(); const project = props.projectId
  if (!project) { items.value = []; total.value = 0; return }
  const request = new AbortController(); listRequest = request; loading.value = true; error.value = ''
  try {
    const data = await wordComparisonHistoryApi.list(project, request.signal)
    if (request.signal.aborted || props.projectId !== project) return
    items.value = data.items.map(item => { const repository = data.repositories?.find(r => r.runId === item.gitProgressRunId); return { ...item, repositoryId: repository?.repositoryId, repositoryUrl: repository?.repositoryUrl } }); total.value = data.total
    try {
      const notes = await wordComparisonNotesApi.list(project, request.signal)
      if (!disposed && !request.signal.aborted && props.projectId === project) { annotations.value = Object.fromEntries(notes.items.map(note => [note.comparisonId, note])); notesAvailable.value = true }
    } catch { if (!disposed && !request.signal.aborted && props.projectId === project) notesAvailable.value = false }
  } catch (e) { if (!request.signal.aborted) error.value = e instanceof Error ? e.message : 'Chưa tải được lịch sử đối chiếu.' }
  finally { if (listRequest === request) loading.value = false }
}
async function open(id: string) {
  if (deletingId.value || renaming.value) return
  detailRequest?.abort(); const project = props.projectId, request = new AbortController()
  detailRequest = request; opening.value = true; error.value = ''; detail.value = null
  try {
    const data = await wordComparisonHistoryApi.get(id, request.signal)
    if (!request.signal.aborted && props.projectId === project && data.projectId === project) detail.value = data
  } catch (e) { if (!request.signal.aborted) error.value = e instanceof Error ? e.message : 'Chưa mở được kết quả đã lưu.' }
  finally { if (detailRequest === request) opening.value = false }
}
async function remove(item: WordComparisonHistoryItem) {
  if (noteSaving.value || !canManage.value || item.canDelete === false || deletingId.value || renaming.value || opening.value || props.blocked) return
  if (!window.confirm(`Xóa kết quả đối chiếu ${item.score}% của “${item.title || item.fileName}” (${time(item.completedAt)})?\nFile Word đã nộp được giữ nguyên. Tỷ lệ gần nhất sẽ lấy theo các kết quả còn lại.`)) return
  const project = props.projectId
  listRequest?.abort(); loading.value = false
  deletingId.value = item.id; error.value = ''; message.value = ''
  try {
    await wordComparisonHistoryApi.remove(item.id)
    if (disposed || props.projectId !== project) return
    if (detail.value?.id === item.id) close()
    if (editingId.value === item.id) editingId.value = ''
    await load()
    if (disposed || props.projectId !== project) return
    message.value = 'Đã xóa kết quả đối chiếu. File Word đã nộp được giữ nguyên.'
    emit('removed', item)
  } catch (e) {
    if (!disposed && props.projectId === project) {
      const text = e instanceof Error ? e.message : 'Chưa xóa được kết quả đối chiếu.'
      await load()
      if (!disposed && props.projectId === project) error.value = text + ' Nếu backend đang chạy bản cũ, hãy cập nhật và khởi động lại backend.'
    }
  } finally { if (!disposed && props.projectId === project) deletingId.value = '' }
}
function editTitle(item: WordComparisonHistoryItem) {
  if (noteSaving.value || !canManage.value || item.canRename === false || deletingId.value || renaming.value || props.blocked) return
  editingId.value = item.id; draftTitle.value = item.title || item.fileName
  error.value = ''; message.value = ''
}
async function rename(item: WordComparisonHistoryItem) {
  if (noteSaving.value || !canManage.value || item.canRename === false || renaming.value || deletingId.value || props.blocked) return
  const title = draftTitle.value.trim()
  if (!title || title.length > 200 || /[\u0000-\u001f\u007f-\u009f]/u.test(title)) {
    error.value = 'Tên kết quả phải có từ 1 đến 200 ký tự, không chứa ký tự điều khiển.'; return
  }
  const project = props.projectId
  listRequest?.abort(); loading.value = false
  renaming.value = true; error.value = ''; message.value = ''
  try {
    const saved = await wordComparisonHistoryApi.rename(item.id, title)
    if (disposed || props.projectId !== project) return
    items.value = items.value.map(row => row.id === saved.id ? { ...row, title: saved.title } : row)
    if (detail.value?.id === saved.id) detail.value = { ...detail.value, title: saved.title }
    editingId.value = ''; message.value = 'Đã đổi tên kết quả đối chiếu.'
  } catch (e) {
    if (!disposed && props.projectId === project) error.value = e instanceof Error ? e.message : 'Chưa đổi được tên kết quả.'
  } finally { if (!disposed && props.projectId === project) renaming.value = false }
}
function close() { detailRequest?.abort(); detail.value = null; opening.value = false }
defineExpose({ open })
watch(() => props.projectId, () => { close(); annotations.value = {}; sourceFilter.value = 'all'; repositoryFilter.value = 'all'; page.value = 1; editingId.value = ''; renaming.value = false; message.value = ''; error.value = ''; deletingId.value = ''; items.value = []; total.value = 0; void load() }, { immediate: true })
watch(() => props.refreshKey, () => void load())
onUnmounted(() => { disposed = true; listRequest?.abort(); detailRequest?.abort() })

const { listQuery, canSearch, filterList } = useListSearch(true)
watch([sourceFilter, repositoryFilter, listQuery], () => { page.value = 1 })
watch(pages, count => { page.value = Math.min(page.value, count) })
</script>
<template>
  <section class="comparison-history">
    <div class="heading"><h3>Lịch sử đối chiếu <span class="iw-count">{{ total }}</span></h3><button type="button" :disabled="loading || !!deletingId || renaming || !projectId" @click="load">Làm mới lịch sử</button></div>
    <div class="iw-history-filters"><label>Nguồn Word<select v-model="sourceFilter" aria-label="Nguồn Word trong lịch sử"><option value="all">Tất cả nguồn</option><option value="submitted">Bản nộp của sinh viên</option><option value="direct">File chọn để đối chiếu</option><option value="unknown">Chưa xác định nguồn</option></select></label><label>Repository<select v-model="repositoryFilter" aria-label="Repository trong lịch sử"><option value="all">Tất cả repository</option><option v-for="repository in repositoryOptions" :key="repository.id" :value="repository.id">{{ repository.label }}</option></select></label></div>
    <p v-if="message" role="status" class="success">{{ message }}</p>
    <p v-if="error" role="alert" class="error">{{ error }}</p>
    <p v-if="loading" role="status">Đang tải lịch sử đối chiếu…</p>
    <p v-else-if="!items.length && !error" class="hint">Chưa có kết quả đối chiếu được lưu.</p>
    <p v-if="total > items.length" class="hint">Hiển thị {{ items.length }} kết quả mới nhất trong {{ total }} lượt.</p>
    <ListSearch v-if="canSearch" v-model="listQuery" :items="items" label="Tìm kiếm lịch sử đối chiếu" /><ol class="snapshots"><li v-for="item in paged" :key="item.id">
      <div class="iw-history-score"><strong>{{ item.score }}%</strong><small>Có bằng chứng Git</small></div>
      <div class="iw-history-body"><strong>{{ item.title || item.fileName }}</strong><p class="iw-history-source"><span class="iw-source-badge">{{ wordSourceLabel(item, annotations[item.id]) }}</span><span v-if="item.repositoryUrl">{{ item.repositoryUrl.replace('https://github.com/', '') }}</span></p>
        <p v-if="item.title" class="hint">File Word gốc: {{ item.fileName }}</p>
        <p class="hint">{{ item.baseSha.slice(0, 8) }} → {{ item.headSha.slice(0, 8) }} · {{ time(item.completedAt) }} · {{ item.actorName }}</p>
        <p class="hint iw-history-counts"><span>{{ item.full }} đầy đủ</span> · <span>{{ item.partial }} một phần</span> · <span>{{ item.missing }} chưa tìm thấy</span></p><p v-if="annotations[item.id]?.text" class="iw-note-preview"><strong>Nhận xét GV:</strong> {{ annotations[item.id]?.text }}</p>
      </div><div class="snapshot-actions"><button type="button" :disabled="opening || !!deletingId || renaming || noteSaving" @click="open(item.id)" class="primary">Xem kết quả</button>
        <button v-if="canManage" type="button" :disabled="!!deletingId || renaming || opening || blocked || noteSaving || item.canRename === false" @click="editTitle(item)">Đổi tên</button>
        <button v-if="canManage" type="button" class="danger" :disabled="!!deletingId || renaming || opening || blocked || noteSaving || item.canDelete === false"
          :title="blocked ? 'Chờ hoàn tất hoặc dừng lượt đối chiếu đang chạy.' : undefined" @click="remove(item)">{{ deletingId === item.id ? 'Đang xóa…' : 'Xóa kết quả đối chiếu' }}</button>
      </div>
      <form v-if="editingId === item.id" class="rename-form" @submit.prevent="rename(item)">
        <label :for="`comparison-title-${item.id}`">Tên kết quả đối chiếu</label>
        <input :id="`comparison-title-${item.id}`" v-model="draftTitle" type="text" maxlength="200" required :disabled="renaming" />
        <span class="hint">Tên hiển thị tối đa 200 ký tự. Giữ nguyên file Word, tỷ lệ và bằng chứng đã lưu.</span>
        <div class="snapshot-actions"><button type="submit" :disabled="renaming || !!deletingId || blocked">{{ renaming ? 'Đang lưu tên…' : 'Lưu tên' }}</button><button type="button" :disabled="renaming" @click="editingId = ''">Hủy</button></div>
      </form>
    </li></ol>
    <p v-if="items.length && !filtered.length" class="hint">Không có kết quả phù hợp với bộ lọc.</p>
    <div class="iw-history-footer"><p class="iw-info">Xem kết quả đã lưu không chạy lại AI.</p><nav aria-label="Trang lịch sử đối chiếu"><button type="button" :disabled="page <= 1" @click="page--" aria-label="Trang trước">‹</button><span>Trang {{ page }} / {{ pages }}</span><button type="button" :disabled="page >= pages" @click="page++" aria-label="Trang sau">›</button></nav></div>
    <p v-if="!notesAvailable && items.length" class="hint">Chưa tải được thông tin nguồn và nhận xét mở rộng. Các kết quả đối chiếu đã lưu vẫn xem được.</p>
    <p v-if="opening" role="status">Đang mở kết quả đã lưu…</p>
    <section v-if="detail" class="saved-detail" aria-label="Kết quả đối chiếu đã lưu">
      <div class="heading"><h4>Kết quả đã lưu · {{ detail.title || detail.fileName }}</h4><button type="button" @click="close">Đóng kết quả</button></div>
      <p class="hint">File Word gốc: {{ detail.fileName }}</p>
      <p class="hint">{{ detail.baseSha.slice(0, 8) }} → {{ detail.headSha.slice(0, 8) }} · {{ time(detail.completedAt) }} · {{ detail.actorName }}</p>
      <p class="hint">Mô hình: {{ detail.modelName }} · Quy tắc: {{ detail.ruleVersion }}</p>
      <p class="iw-source-badge">{{ wordSourceLabel(detail, annotations[detail.id]) }}</p>
      <WordComparisonResultView :result="detail.result" :selection="detail.selection" />
      <WordComparisonLecturerNote :comparison-id="detail.id" :project-id="projectId" :blocked="blocked || !!deletingId || renaming" @busy="noteSaving = $event" @saved="note => annotations[note.comparisonId] = note" />
    </section>
  </section>
</template>
<style scoped>
.comparison-history { padding: 1.25rem; border: 1px solid #e1e7f0; border-radius: 12px; background: #fff; min-width: 0; }
.heading, .snapshots li { display: flex; align-items: center; justify-content: space-between; gap: .75rem; flex-wrap: wrap; }
h3, h4 { margin: 0; } .hint { font-size: .85rem; color: #64748b; line-height: 1.6; overflow-wrap: anywhere; }
.snapshots { list-style: none; padding: 0; } .snapshots li { border-top: 1px solid #e1e7f0; padding: .85rem 0; overflow-wrap: anywhere; }
.snapshots li > div { flex: 1; min-width: 200px; } .error { color: #b91c1c; }
.rename-form { flex-basis: 100%; display: grid; gap: .5rem; padding: .75rem; background: #f8fafc; border-radius: 8px; min-width: 0; }
.rename-form input { width: 100%; box-sizing: border-box; padding: .6rem; border: 1px solid #cbd5e1; border-radius: 6px; font: inherit; }
.snapshot-actions { display: flex; flex-wrap: wrap; gap: .5rem; }
.success { color: #166534; } button.danger { color: #b91c1c; border-color: #fecaca; }
.saved-detail { border-top: 2px solid #dbeafe; margin-top: 1rem; padding-top: 1rem; }
button { border: 1px solid #cbd5e1; padding: .5rem .7rem; border-radius: 6px; font: inherit; background: #fff; color: #2452b8; cursor: pointer; }
button:disabled { opacity: .5; cursor: default; } button:focus-visible { outline: 3px solid #93b4fb; outline-offset: 2px; }
</style>
