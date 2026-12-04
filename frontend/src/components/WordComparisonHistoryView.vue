<script setup lang="ts">
import { onUnmounted, ref, watch } from 'vue'
import { wordComparisonHistoryApi, type WordComparisonHistoryItem, type WordComparisonHistoryDetail } from '../features/integration/wordComparisonHistory.api'
import WordComparisonResultView from './WordComparisonResultView.vue'
const props = defineProps<{ projectId: string; refreshKey?: number }>()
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
    items.value = data.items; total.value = data.total
  } catch (e) { if (!request.signal.aborted) error.value = e instanceof Error ? e.message : 'Chưa tải được lịch sử đối chiếu.' }
  finally { if (listRequest === request) loading.value = false }
}
async function open(id: string) {
  detailRequest?.abort(); const project = props.projectId, request = new AbortController()
  detailRequest = request; opening.value = true; error.value = ''; detail.value = null
  try {
    const data = await wordComparisonHistoryApi.get(id, request.signal)
    if (!request.signal.aborted && props.projectId === project && data.projectId === project) detail.value = data
  } catch (e) { if (!request.signal.aborted) error.value = e instanceof Error ? e.message : 'Chưa mở được kết quả đã lưu.' }
  finally { if (detailRequest === request) opening.value = false }
}
function close() { detailRequest?.abort(); detail.value = null; opening.value = false }
defineExpose({ open })
watch(() => props.projectId, () => { close(); items.value = []; total.value = 0; void load() }, { immediate: true })
watch(() => props.refreshKey, () => void load())
onUnmounted(() => { listRequest?.abort(); detailRequest?.abort() })
</script>
<template>
  <section class="comparison-history">
    <div class="heading"><h3>Lịch sử đối chiếu <span>({{ total }})</span></h3><button type="button" :disabled="loading || !projectId" @click="load">Làm mới lịch sử</button></div>
    <p class="hint">Lưu % có bằng chứng, nội dung Word, chi tiết từng ý và bằng chứng Git của từng lượt đã hoàn tất. Xem lại không chạy AI và không thay đổi điểm Milestone.</p>
    <p v-if="error" role="alert" class="error">{{ error }}</p>
    <p v-if="loading" role="status">Đang tải lịch sử đối chiếu…</p>
    <p v-else-if="!items.length && !error" class="hint">Chưa có kết quả đối chiếu được lưu.</p>
    <p v-if="total > items.length" class="hint">Hiển thị {{ items.length }} kết quả mới nhất trong {{ total }} lượt.</p>
    <ol class="snapshots"><li v-for="item in items" :key="item.id">
      <div><strong>{{ item.score }}% · {{ item.fileName }}</strong>
        <p class="hint">{{ item.baseSha.slice(0, 8) }} → {{ item.headSha.slice(0, 8) }} · {{ time(item.completedAt) }} · {{ item.actorName }}</p>
        <p class="hint">{{ item.full }} đầy đủ · {{ item.partial }} một phần · {{ item.missing }} chưa tìm thấy</p>
      </div><button type="button" :disabled="opening" @click="open(item.id)">Xem kết quả đã lưu</button>
    </li></ol>
    <p v-if="opening" role="status">Đang mở kết quả đã lưu…</p>
    <section v-if="detail" class="saved-detail" aria-label="Kết quả đối chiếu đã lưu">
      <div class="heading"><h4>Kết quả đã lưu · {{ detail.fileName }}</h4><button type="button" @click="close">Đóng kết quả</button></div>
      <p class="hint">{{ detail.baseSha.slice(0, 8) }} → {{ detail.headSha.slice(0, 8) }} · {{ time(detail.completedAt) }} · {{ detail.actorName }}</p>
      <p class="hint">Mô hình: {{ detail.modelName }} · Quy tắc: {{ detail.ruleVersion }}</p>
      <WordComparisonResultView :result="detail.result" :selection="detail.selection" />
    </section>
  </section>
</template>
<style scoped>
.comparison-history { padding: 1.25rem; border: 1px solid #e1e7f0; border-radius: 12px; background: #fff; min-width: 0; }
.heading, .snapshots li { display: flex; align-items: center; justify-content: space-between; gap: .75rem; flex-wrap: wrap; }
h3, h4 { margin: 0; } .hint { font-size: .85rem; color: #64748b; line-height: 1.6; overflow-wrap: anywhere; }
.snapshots { list-style: none; padding: 0; } .snapshots li { border-top: 1px solid #e1e7f0; padding: .85rem 0; overflow-wrap: anywhere; }
.snapshots li > div { flex: 1; min-width: 200px; } .error { color: #b91c1c; }
.saved-detail { border-top: 2px solid #dbeafe; margin-top: 1rem; padding-top: 1rem; }
button { border: 1px solid #cbd5e1; padding: .5rem .7rem; border-radius: 6px; font: inherit; background: #fff; color: #2452b8; cursor: pointer; }
button:disabled { opacity: .5; cursor: default; } button:focus-visible { outline: 3px solid #93b4fb; outline-offset: 2px; }
</style>
