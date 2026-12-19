<script setup lang="ts">
import ListSearch from './ListSearch.vue'
import { useListSearch } from '../composables/useListSearch'
import { computed, onUnmounted, ref, watch } from 'vue'
import { gitCheckApi, vietnamScheduledInstant, type GitCheck } from '../features/gitProgress/gitProgress.schedules'
import type { GitProgressRunListItem } from '../features/gitProgress/gitProgress.api'
const props = defineProps<{ projectId: string; repositoryId: string; reports: GitProgressRunListItem[] }>()
const emit = defineEmits<{ reportsChanged: [repositoryId: string] }>()
type PendingSchedule = Pick<GitCheck,'id'|'repositoryLinkId'|'scheduledAt'|'status'>
const localTime = ref(''), items = ref<GitCheck[]>([]), total = ref(0)
const loading = ref(false), saving = ref(false), cancelling = ref(false), loaded = ref(false)
const confirmed = ref<PendingSchedule | null>(null), error = ref(''), message = ref('')
const latest = computed(() => props.reports.find(r => r.status === 'COMPLETED'))
const current = computed<PendingSchedule | null>(() => items.value.find(s => s.repositoryLinkId === props.repositoryId &&
  s.mode === 'ONCE' && ['PENDING','DISPATCHING','QUEUED'].includes(s.status)) ?? confirmed.value)
const valid = computed(() => loaded.value && props.projectId && props.repositoryId && latest.value && !current.value && !!vietnamScheduledInstant(localTime.value))
let request: AbortController | undefined, timer: ReturnType<typeof setTimeout> | undefined, disposed = false, generation = 0
let observed = new Map<string,string>()
const labels: Record<string,string> = { PENDING: 'Chờ đến giờ', DISPATCHING: 'Đang lấy commit', QUEUED: 'Đang chờ báo cáo', COMPLETED: 'Đã hoàn tất', NO_CHANGES: 'Không có thay đổi', FAILED: 'Kiểm tra chưa thành công', CANCELLED: 'Đã hủy' }
function time(value: string) { return new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short', timeStyle: 'short', hour12: false }).format(new Date(value)) }
function localValue(value: string) {
  const date = new Date(new Date(value).getTime() + 7 * 60 * 60 * 1000)
  return date.toISOString().slice(0,16)
}
function stopTimer() { if (timer) clearTimeout(timer); timer = undefined }
async function load() {
  stopTimer(); request?.abort(); const project = props.projectId, version = generation
  if (!project || disposed) return
  const controller = new AbortController(); request = controller; loading.value = true
  const previousId = current.value?.id
  try {
    const data = await gitCheckApi.list(project,controller.signal)
    if (disposed || controller.signal.aborted || generation !== version) return
    for (const row of data.items) {
      const state = `${row.gitProgressRunId}:${row.status}:${row.lastOutcome}:${row.lastCheckedAt}`
      if (observed.has(row.id) && observed.get(row.id) !== state && row.gitProgressRunId) emit('reportsChanged',row.repositoryLinkId)
      observed.set(row.id,state)
    }
    items.value = data.items.filter(row => row.mode === 'ONCE'); total.value = data.total; confirmed.value = null; loaded.value = true
    if (current.value) localTime.value = localValue(current.value.scheduledAt)
    else if (previousId) localTime.value = ''
  } catch (e) { if (!disposed && !controller.signal.aborted && generation === version) error.value = e instanceof Error ? e.message : 'Chưa tải được lịch hẹn.' }
  finally {
    if (request === controller) loading.value = false
    if (!disposed && generation === version && !controller.signal.aborted) timer = setTimeout(() => void load(),15000)
  }
}
async function create() {
  if (!valid.value || saving.value || cancelling.value) return
  const scheduledAt = vietnamScheduledInstant(localTime.value)
  if (!scheduledAt || new Date(scheduledAt).getTime() <= Date.now()) { error.value = 'Chọn ngày giờ trong tương lai theo giờ Việt Nam.'; return }
  const project = props.projectId, repo = props.repositoryId, version = generation
  request?.abort(); stopTimer(); saving.value = true; error.value = ''; message.value = ''
  try {
    const saved = await gitCheckApi.create(project,{ repositoryLinkId: repo, scheduledAt })
    if (disposed || version !== generation) return
    confirmed.value = { id: saved.id,repositoryLinkId: repo,scheduledAt,status:'PENDING' }
    message.value = 'Đã lưu lịch hẹn.'
    await load()
  } catch (e) {
    if (!disposed && version === generation) {
      const failure = e instanceof Error ? e.message : 'Chưa lưu được lịch hẹn.'
      await load(); if (!disposed && version === generation) error.value = failure
    }
  } finally { if (version === generation) saving.value = false }
}
async function cancel() {
  const item = current.value
  if (!item || item.status !== 'PENDING' || saving.value || cancelling.value) return
  if (!window.confirm(`Hủy lịch hẹn hiện tại vào ${time(item.scheduledAt)}?`)) return
  const version = generation; request?.abort(); stopTimer(); cancelling.value = true; error.value = ''; message.value = ''
  try {
    await gitCheckApi.cancel(item.id)
    if (disposed || generation !== version) return
    items.value = items.value.map(row => row.id === item.id ? { ...row,status:'CANCELLED' } : row)
    confirmed.value = null; localTime.value = ''; message.value = 'Đã hủy lịch hẹn hiện tại.'
    await load()
  } catch (e) {
    if (!disposed && generation === version) { const failure = e instanceof Error ? e.message : 'Chưa hủy được lịch hẹn.'; await load(); if (!disposed && generation === version) error.value = failure }
  } finally { if (version === generation) cancelling.value = false }
}
function reportUrl(item: GitCheck) { return '/git-progress?' + new URLSearchParams({ projectId:item.projectId,repositoryId:item.repositoryLinkId,runId:item.gitProgressRunId! }).toString() }
watch(() => [props.projectId,props.repositoryId], () => {
  generation++; request?.abort(); stopTimer(); items.value = []; total.value = 0; observed = new Map(); loaded.value = false
  confirmed.value = null; localTime.value = ''; error.value = ''; message.value = ''; saving.value = false; cancelling.value = false; void load()
}, { immediate:true })
onUnmounted(() => { disposed = true; request?.abort(); stopTimer() })

const { listQuery, canSearch, filterList } = useListSearch(true)
</script>
<template>
  <div class="schedule-inline">
    <div class="schedule-fields">
      <label for="git-scheduled-at">Hẹn giờ phân tích <span>(giờ Việt Nam, UTC+7)</span></label>
      <input id="git-scheduled-at" v-model="localTime" aria-label="Ngày giờ hẹn phân tích" type="datetime-local" :disabled="!!current || saving || cancelling || !loaded" />
      <p v-if="current" class="hint">Lịch hiện tại: <strong>{{ time(current.scheduledAt) }}</strong> <span class="schedule-status">{{ labels[current.status] }}</span></p>
      <p v-else-if="!latest" class="hint">Cần một báo cáo đã hoàn tất trong lịch sử để làm mốc.</p>
      <p v-else class="hint">Đến giờ, lấy Head của báo cáo hoàn tất mới nhất làm mốc so với commit mới nhất trên GitHub.</p>
    </div>
    <div class="schedule-action">
      <button v-if="current" type="button" class="cancel-schedule" :disabled="saving || cancelling || current.status !== 'PENDING'"
        :title="current.status !== 'PENDING' ? 'Lượt phân tích đã bắt đầu, không thể hủy lịch đang chạy.' : undefined" @click="cancel">{{ cancelling ? 'Đang hủy…' : 'Hủy lịch hẹn hiện tại' }}</button>
      <button v-else type="button" :disabled="!valid || saving || cancelling" @click="create">{{ saving ? 'Đang lưu…' : 'Lưu lịch hẹn' }}</button>
    </div>
    <div class="schedule-details">
      <p v-if="message" role="status" class="success">{{ message }}</p><p v-if="error" role="alert" class="error">{{ error }}</p>
      <details><summary>Lịch hẹn của đồ án ({{ total }})</summary>
        <button type="button" class="refresh" :disabled="loading || saving || cancelling || !projectId" @click="error = ''; load()">Làm mới lịch</button>
        <p v-if="!items.length && !loading && !error" class="hint">Chưa có lịch hẹn.</p>
        <ListSearch v-if="canSearch" v-model="listQuery" :items="items" label="Tìm kiếm lịch hẹn" /><article v-for="item in filterList(items)" :key="item.id" class="schedule-row">
          <div><strong>{{ time(item.scheduledAt) }}</strong> · <span>{{ labels[item.status] || item.status }}</span>
            <p class="hint">{{ item.repositoryUrl }}</p><p v-if="item.message" class="hint">{{ item.message }}</p>
            <p v-if="item.baseSha" class="hint">{{ item.baseSha.slice(0,9) }} → {{ item.headSha ? item.headSha.slice(0,9) : 'Đang lấy commit' }}</p></div>
          <a v-if="item.gitProgressRunId" :href="reportUrl(item)">Xem báo cáo</a>
        </article>
        <p class="hint">Backend cần đang chạy để thực hiện lịch. Lịch đến hạn khi backend tắt sẽ được xử lý khi backend hoạt động lại.</p>
      </details>
    </div>
  </div>
</template>
<style scoped>
.schedule-inline { grid-column:1 / -1; display:grid; grid-template-columns:minmax(0,1fr) minmax(190px,auto); align-items:start; gap:.7rem 1.25rem; margin-top:.4rem; padding:1.2rem; border:1px solid #e1e8f4; border-radius:12px; background:#f8faff; }
.schedule-fields { grid-column:1; display:grid; gap:.4rem; min-width:0; }
.schedule-status { display:inline-block; color:#2452b8; background:#e7efff; border-radius:30px; padding:.15rem .6rem; margin-left:.35rem; }
label { font-weight:600; } label span { font-weight:400; font-size:.85rem; color:#64748b; }
input { width:100%; min-width:0; box-sizing:border-box; min-height:42px; padding:.55rem; border:1px solid #d9e1ed; border-radius:9px; font:inherit; background:var(--surface,#fff); color:inherit; }
.schedule-action { grid-column:2; align-self:start; padding-top:1.8rem; }
.schedule-action button { width:100%; min-height:42px; }
.schedule-details { grid-column:1 / -1; min-width:0; }
.hint { font-size:.85rem; color:#64748b; line-height:1.5; margin:.2rem 0; overflow-wrap:anywhere; }
button,a { font:inherit; } button { padding:.65rem .8rem; border:0; border-radius:9px; background:#1d4ed8; color:white; cursor:pointer; }
button:disabled { opacity:.55; cursor:default; } button.cancel-schedule { background:#fff; color:#b91c1c; border:1px solid #fca5a5; }
button.refresh { margin:.7rem 0; padding:.4rem .6rem; background:#f1f5f9; color:#2452b8; }
summary { cursor:pointer; font-size:.88rem; color:#475569; }
.schedule-row { display:flex; justify-content:space-between; gap:1rem; flex-wrap:wrap; border-top:1px solid #e2e8f0; padding:.7rem 0; }
.schedule-row > div { min-width:0; flex:1; } .success { color:#166534; } .error { color:#b91c1c; }
button:focus-visible,a:focus-visible,input:focus-visible { outline:3px solid #93b4fb; outline-offset:2px; }
@media(max-width:900px) { .schedule-fields { grid-column:1 / -1; }.schedule-action { grid-column:1 / -1; padding-top:0; } }
</style>
