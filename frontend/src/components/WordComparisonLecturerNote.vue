<script setup lang="ts">
import { computed, onUnmounted, ref, watch } from 'vue'
import { wordComparisonNotesApi, type WordComparisonAnnotation } from '../features/integration/wordComparisonHistory.api'
const props = defineProps<{ comparisonId: string; projectId: string; blocked?: boolean }>()
const emit = defineEmits<{ saved: [WordComparisonAnnotation]; busy: [boolean] }>()
const note = ref<WordComparisonAnnotation | null>(null), draft = ref(''), canWrite = ref(false), loading = ref(false), saving = ref(false)
const error = ref(''), message = ref(''), ready = ref(false)
let request: AbortController | undefined, generation = 0, disposed = false
const dirty = computed(() => draft.value.trim() !== (note.value?.text ?? ''))
watch(saving, value => emit('busy', value), { flush: 'sync' })
async function load(retainDraft = false) {
  request?.abort(); const id = props.comparisonId, project = props.projectId, version = ++generation
  if (!id || !project) return
  const controller = new AbortController(); request = controller; loading.value = true; error.value = ''; ready.value = false
  try {
    const data = await wordComparisonNotesApi.get(id, controller.signal)
    if (disposed || controller.signal.aborted || version !== generation) return
    if (data.projectId !== project || data.comparisonId !== id) throw new Error('Nhận xét không thuộc báo cáo đang xem.')
    note.value = data.note; canWrite.value = data.canWrite; ready.value = true
    if (!retainDraft) draft.value = data.note?.text ?? ''
  } catch (e) { if (!disposed && !controller.signal.aborted && version === generation) error.value = e instanceof Error ? e.message : 'Chưa tải được nhận xét.' }
  finally { if (version === generation) loading.value = false }
}
async function save() {
  if (!canWrite.value || !ready.value || saving.value || props.blocked || !dirty.value || !draft.value.trim() || draft.value.trim().length > 4000) return
  const version = generation, id = props.comparisonId
  saving.value = true; error.value = ''; message.value = ''
  try {
    const saved = await wordComparisonNotesApi.save(id, draft.value.trim(), note.value?.version ?? null)
    if (disposed || version !== generation || props.comparisonId !== id) return
    note.value = saved; draft.value = saved.text; message.value = 'Đã lưu nhận xét của giảng viên.'; emit('saved', saved)
  } catch (e) { if (!disposed && version === generation) error.value = e instanceof Error ? e.message : 'Chưa lưu được nhận xét.' }
  finally { if (version === generation) saving.value = false }
}
watch(() => [props.comparisonId, props.projectId], () => { note.value = null; draft.value = ''; canWrite.value = false; saving.value = false; message.value = ''; void load() }, { immediate: true })
onUnmounted(() => { disposed = true; generation++; request?.abort(); emit('busy', false) })
const time = (value: string) => new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short', timeStyle: 'short', hour12: false }).format(new Date(value))
</script>
<template>
  <section class="iw-note" aria-label="Nhận xét của giảng viên">
    <h4>Nhận xét của giảng viên</h4>
    <p v-if="loading" class="hint" role="status">Đang tải nhận xét…</p>
    <p v-if="error" class="iw-note-error" role="alert">{{ error }} <button type="button" class="iw-button" :disabled="loading || saving" @click="load(true)">Tải lại nhận xét</button></p>
    <p v-if="message" class="iw-note-success" role="status">{{ message }}</p>
    <template v-if="ready">
      <p v-if="note?.text" class="iw-note-meta">{{ note.actorName }}<span v-if="note.updatedAt"> · {{ time(note.updatedAt) }}</span></p>
      <form v-if="canWrite" @submit.prevent="save"><label>Góp ý cho lượt đối chiếu này<textarea v-model="draft" rows="3" maxlength="4000" :disabled="saving || blocked" placeholder="Ghi góp ý và nội dung sinh viên cần bổ sung…" /></label><div class="iw-actions"><button class="iw-button primary" type="submit" :disabled="!dirty || !draft.trim() || saving || blocked">{{ saving ? 'Đang lưu…' : 'Lưu nhận xét' }}</button><button v-if="dirty" class="iw-button" type="button" :disabled="saving" @click="draft = note?.text ?? ''">Hủy thay đổi</button><small v-if="dirty">Chưa lưu nhận xét</small></div></form>
      <p v-else class="iw-note-text">{{ note?.text || 'Giảng viên chưa ghi nhận xét cho lượt đối chiếu này.' }}</p>
      <small class="hint">Nhận xét này không thay đổi tỷ lệ hoặc bằng chứng AI đã lưu.</small>
    </template>
  </section>
</template>
<style scoped>
.iw-note { margin-top:18px; padding:20px; border:1px solid #e1e7f0; border-radius:12px; background:#fff; min-width:0; }.iw-note h4 { margin:0 0 15px; color:#273c5b; }.iw-note label { display:grid; gap:8px; font-size:13px; }.iw-note textarea { width:100%; box-sizing:border-box; min-width:0; resize:vertical; padding:12px; border:1px solid #d4deed; border-radius:8px; color:#2e435f; background:#fff; font:inherit; line-height:1.6; }.iw-actions { display:flex; flex-wrap:wrap; gap:10px; align-items:center; margin:12px 0; }.iw-note button { border:1px solid #d5dfef; background:#fff; color:#3b64a9; padding:8px 12px; border-radius:8px; cursor:pointer; font:inherit; font-size:12px; }.iw-note button.primary { background:#2d5dcc; color:#fff; border-color:#2d5dcc; }.iw-note button:disabled { opacity:.55; cursor:default; }.iw-note small,.iw-note-meta { font-size:11px; color:#7d8ba0; line-height:1.6; }.iw-note-text { white-space:pre-wrap; overflow-wrap:anywhere; line-height:1.8; font-size:13px; }.iw-note-error { color:#b4485a; font-size:12px; line-height:1.7; }.iw-note-success { color:#2b7950; font-size:12px; }.iw-note :focus-visible { outline:3px solid #a9c1ef; outline-offset:2px; }
</style>
