<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { useAuthStore } from '../stores/auth'
import { useNotificationBadgeStore } from '../stores/notificationBadge'
import { v08Api, type NotificationV08 } from '../features/v08/v08.api'
import { categoryLabels, groupNotifications, presentNotification, safeNotificationTarget, type NotificationCategory } from '../features/v08/notificationPresentation'
import { matchesListSearch } from '../utils/listSearch'
const auth = useAuthStore(), badge = useNotificationBadgeStore(), router = useRouter()
const items = ref<NotificationV08[]>([]), loading = ref(false), error = ref(''), message = ref('')
const tab = ref<'all'|'unread'|'attention'>('unread'), query = ref(''), category = ref<NotificationCategory|'all'>('all')
const page = ref(0), total = ref(0), hasMore = ref(false), operation = ref('')
let disposed = false, sequence = 0, initialized = false, request: AbortController | undefined
const tabButtons = ref<HTMLButtonElement[]>([])
function tabKey(event: KeyboardEvent, index: number) {
  const values = ['all','unread','attention'] as const
  const next = event.key === 'Home' ? 0 : event.key === 'End' ? 2 : event.key === 'ArrowRight' ? (index+1)%3 : event.key === 'ArrowLeft' ? (index+2)%3 : -1
  if (next < 0) return
  event.preventDefault(); tab.value = values[next]!; tabButtons.value[next]?.focus()
}
const unread = computed(() => badge.unread ?? 0)
const groups = computed(() => groupNotifications(items.value))
const shown = computed(() => groups.value.filter(group =>
  (tab.value === 'all' || group.unread > 0 && (tab.value === 'unread' || !!group.presentation.target)) &&
  (category.value === 'all' || group.presentation.category === category.value) &&
  matchesListSearch([group.presentation.title,group.presentation.categoryLabel,...group.entries.map(item => item.message)],query.value)))
const dayKey = (date: Date) => new Intl.DateTimeFormat('en-CA',{timeZone:'Asia/Ho_Chi_Minh',year:'numeric',month:'2-digit',day:'2-digit'}).format(date)
function bucket(value: string) {
  const date = new Date(value)
  if (!Number.isFinite(date.getTime())) return 'Trước đó'
  if (dayKey(date) === dayKey(new Date())) return 'Hôm nay'
  if (dayKey(date) === dayKey(new Date(Date.now()-86400000))) return 'Hôm qua'
  return 'Trước đó'
}
const sections = computed(() => ['Hôm nay','Hôm qua','Trước đó'].map(title => ({ title, groups:shown.value.filter(g => bucket(g.latest.createdAt) === title) })).filter(s => s.groups.length))
function time(value: string) {
  const date = new Date(value)
  return Number.isFinite(date.getTime()) ? new Intl.DateTimeFormat('vi-VN',{timeZone:'Asia/Ho_Chi_Minh',day:'2-digit',month:'2-digit',year:'numeric',hour:'2-digit',minute:'2-digit',hour12:false}).format(date) : 'Chưa rõ thời gian'
}
async function load(more = false) {
  if (loading.value || badge.mutating) return
  request?.abort(); const current = ++sequence, actor = auth.currentUser?.userId, ticket = badge.ticket()
  if (!ticket) return
  const next = more ? page.value+1 : 1, controller = new AbortController(); request = controller
  loading.value = true; error.value = ''
  try {
    const result = await v08Api.notifications({page:next,pageSize:50,signal:controller.signal})
    if (disposed || current !== sequence || actor !== auth.currentUser?.userId) return
    items.value = more ? [...new Map([...items.value,...result.items].map(item=>[item.id,item])).values()] : result.items
    page.value = result.page ?? next; total.value = result.total ?? items.value.length; hasMore.value = result.hasMore ?? false
    badge.publish(ticket,result.unreadCount)
    if (!initialized) { tab.value = unread.value ? 'unread':'all'; initialized = true }
  } catch(e) { if (!disposed && current === sequence && !controller.signal.aborted) error.value = e instanceof Error ? e.message : 'Không tải được thông báo.' }
  finally { if (!disposed && current === sequence) loading.value = false }
}
async function mark(ids: string[], all = false): Promise<boolean> {
  const unique = [...new Set(ids)], ticket = badge.beginMutation()
  if (!ticket) return false
  sequence++; request?.abort(); loading.value = false; operation.value = all ? 'all' : unique.join(','); error.value = ''; message.value = ''
  try {
    const result = all ? await v08Api.markAllRead() : await v08Api.markNotificationsRead(unique)
    const accepted = badge.finishMutation(ticket,result ? result.unreadCount : undefined)
    if (!accepted || disposed || ticket.actor !== auth.currentUser?.userId) return false
    const changed = new Set(unique)
    items.value = items.value.map(item => all || changed.has(item.id) ? {...item,isRead:true} : item)
    message.value = all ? 'Đã đánh dấu toàn bộ thông báo của bạn là đã đọc.' : 'Đã đánh dấu thông báo được chọn là đã đọc.'
    if (!result) await load()
    return true
  } catch(e) {
    badge.finishMutation(ticket)
    if (!disposed && ticket.actor === auth.currentUser?.userId) error.value = e instanceof Error ? e.message : 'Không cập nhật được trạng thái đọc. Hãy tải lại.'
    return false
  } finally { if (!disposed && ticket.actor === auth.currentUser?.userId) operation.value = '' }
}
async function open(item: NotificationV08, entries: NotificationV08[] = [item]) {
  const target = safeNotificationTarget(item.targetUrl)
  if (!target || badge.mutating || loading.value) return
  const ids = entries.filter(entry => !entry.isRead).map(entry=>entry.id)
  if (ids.length && !await mark(ids)) return
  try { await router.push(target) } catch(e) { error.value = e instanceof Error ? e.message : 'Không mở được nội dung liên quan.' }
}
const icons: Record<NotificationCategory,string[]> = {
 progress:['m12 3 10 18H2L12 3Z','M12 9v5m0 3v1'],requests:['M15 21v-2a4 4 0 0 0-4-4H7a4 4 0 0 0-4 4v2','M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8Z','M20 8v6m-3-3h6'],
 results:['M5 3h14v18H5z','m8 12 3 3 5-6'],plans:['M5 3v19','M5 4h14l-3 5 3 5H5'],weekly:['M6 2h8l5 5v15H6z','M14 2v6h5','M9 12h7m-7 4h7'],guidance:['M6 3h13v18H6z','M3 6h5M3 11h5M3 16h5','M11 7h4m-4 4h4'],system:['M12 8v5m0 4v1','M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20Z'],
}
watch(() => auth.currentUser?.userId, () => { sequence++; request?.abort(); loading.value=false; items.value=[]; total.value=0; hasMore.value=false; initialized=false; operation.value=''; error.value=''; message.value=''; if (auth.currentUser) void load() })
onMounted(() => { void load() })
onUnmounted(() => { disposed=true; sequence++; request?.abort() })
</script>
<template>
  <section class="notification-center" aria-label="Trung tâm thông báo" :aria-busy="loading || badge.mutating">
    <header class="center-heading"><div><h2>Thông báo</h2><p>Theo dõi cập nhật và công việc cần xử lý.</p></div><div class="heading-actions">
      <button type="button" :disabled="loading || badge.mutating" @click="load()">{{ loading ? 'Đang tải…':'Làm mới' }}</button>
      <button type="button" :disabled="loading || badge.mutating || !unread" @click="mark([],true)">{{ operation === 'all' ? 'Đang cập nhật…':'Đánh dấu toàn bộ đã đọc' }}</button>
    </div></header>
    <div class="filter-card"><div class="filter-tabs" role="tablist" aria-label="Trạng thái thông báo">
      <button id="notice-tab-all" :ref="el => { if (el) tabButtons[0] = el as HTMLButtonElement }" :tabindex="tab === 'all' ? 0 : -1" @keydown="tabKey($event,0)" type="button" role="tab" :aria-selected="tab === 'all'" aria-controls="notice-list" @click="tab='all'">Tất cả</button>
      <button id="notice-tab-unread" :ref="el => { if (el) tabButtons[1] = el as HTMLButtonElement }" :tabindex="tab === 'unread' ? 0 : -1" @keydown="tabKey($event,1)" type="button" role="tab" :aria-selected="tab === 'unread'" aria-controls="notice-list" @click="tab='unread'">Chưa đọc <span>{{ unread }}</span></button>
      <button id="notice-tab-attention" :ref="el => { if (el) tabButtons[2] = el as HTMLButtonElement }" :tabindex="tab === 'attention' ? 0 : -1" @keydown="tabKey($event,2)" type="button" role="tab" :aria-selected="tab === 'attention'" aria-controls="notice-list" @click="tab='attention'">Cần xử lý</button>
    </div><div class="filter-fields"><label class="search-field"><span>Tìm kiếm thông báo</span><input v-model="query" type="search" maxlength="200" placeholder="Tìm nội dung, sinh viên hoặc đồ án…"></label>
      <label><span>Loại thông báo</span><select v-model="category"><option value="all">Tất cả loại thông báo</option><option v-for="(label,key) in categoryLabels" :key="key" :value="key">{{ label }}</option></select></label>
      <button v-if="query || category !== 'all'" type="button" class="clear-filter" @click="query='';category='all'">Xóa bộ lọc</button>
    </div></div>
    <p class="list-caption"><strong>{{ unread }}</strong> thông báo chưa đọc<span v-if="items.length"> · {{ shown.length }} nhóm hiển thị từ {{ items.length }} thông báo đã tải / {{ total }} tổng số</span></p>
    <p v-if="hasMore" class="muted">Bộ lọc áp dụng cho thông báo đã tải. Bấm “Tải thêm thông báo” để xem các bản cũ hơn.</p>
    <p v-if="message" role="status" class="success-message">{{ message }}</p><p v-if="error" role="alert" class="error-message">{{ error }}<span v-if="items.length"> Danh sách đã tải được giữ nguyên.</span></p>
    <p v-if="loading && !items.length" role="status" class="empty">Đang tải thông báo…</p>
    <div id="notice-list" role="tabpanel" :aria-labelledby="'notice-tab-'+tab">
      <div v-if="!loading && !error && !shown.length" class="empty"><strong>{{ !items.length && !error ? 'Chưa có thông báo.' : tab === 'unread' && !query && category === 'all' ? 'Không còn thông báo chưa đọc trong danh sách đã tải.' : 'Không có thông báo phù hợp với bộ lọc.' }}</strong><p>Thử xóa bộ lọc, chọn Tất cả hoặc tải thêm thông báo.</p><button v-if="tab !== 'all'" type="button" @click="tab='all'">Xem tất cả</button></div>
      <section v-for="section in sections" :key="section.title" class="date-section"><h3>{{ section.title }}</h3>
        <article v-for="group in section.groups" :key="group.id" class="notice-card" :class="[{unread:group.unread>0},group.presentation.severity]" :data-notification-id="group.latest.id">
          <div class="notice-icon" :class="group.presentation.category" aria-hidden="true"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path v-for="d in icons[group.presentation.category]" :key="d" :d="d" /></svg></div>
          <div class="notice-content"><div class="notice-title"><span class="category-chip" :class="group.presentation.category">{{ group.presentation.categoryLabel }}</span><h4>{{ group.presentation.title }}</h4></div>
            <p class="preview">{{ group.latest.message }}</p><p v-if="group.entries.length>1 && group.unread" class="group-count">{{ group.unread }} cập nhật chưa đọc trong nhóm</p>
            <details class="notice-detail"><summary>Xem chi tiết</summary><p>{{ group.latest.message }}</p><span v-if="!group.presentation.target" class="muted">Chưa có liên kết nội dung khả dụng.</span></details>
            <details v-if="group.entries.length>1" class="notice-history"><summary>Xem {{ group.entries.length-1 }} cập nhật trước</summary><ul><li v-for="older in group.entries.slice(1)" :key="older.id"><time :datetime="older.createdAt">{{ time(older.createdAt) }}</time><span class="older-status">{{ older.isRead?'Đã đọc':'Chưa đọc' }}</span><p>{{ older.message }}</p><div class="older-actions">
              <button v-if="safeNotificationTarget(older.targetUrl)" type="button" :disabled="badge.mutating || loading" @click="open(older)">{{ presentNotification(older).action }}</button><button v-if="!older.isRead" type="button" :disabled="badge.mutating || loading" @click="mark([older.id])">Đánh dấu đã đọc</button></div></li></ul></details>
          </div>
          <div class="notice-right"><div class="notice-time"><time :datetime="group.latest.createdAt">{{ time(group.latest.createdAt) }}</time><span v-if="group.unread" class="unread-dot" :aria-label="group.unread+' cập nhật chưa đọc'"></span><span v-else class="read-label">Đã đọc</span></div>
            <div class="notice-actions"><button v-if="group.presentation.target" type="button" class="primary" :disabled="badge.mutating || loading" @click="open(group.latest,group.entries)">{{ group.presentation.action }}</button>
              <button v-if="group.unread" type="button" class="read-action" :disabled="badge.mutating || loading" @click="mark(group.entries.filter(item=>!item.isRead).map(item=>item.id))">{{ group.entries.length>1 ? 'Đánh dấu nhóm đã đọc':'Đánh dấu đã đọc' }}</button></div>
          </div>
        </article>
      </section>
    </div>
    <button v-if="hasMore" type="button" class="load-more" :disabled="loading || badge.mutating" @click="load(true)">{{ loading?'Đang tải…':'Tải thêm thông báo' }}</button>
    <details class="center-help"><summary>Cách hoạt động</summary><p>Cần xử lý gồm nhóm chưa đọc có liên kết mở nội dung liên quan; trạng thái công việc thực tế xem tại trang chi tiết. Cảnh báo cùng đối tượng và hạn chót được gom, giữ nguyên các bản cũ. Mở một nhóm sẽ đánh dấu các cập nhật đã tải trong nhóm là đã đọc. “Đánh dấu toàn bộ” áp dụng cho mọi thông báo của bạn, kể cả các trang chưa tải.</p><p>Việc đọc không tự duyệt kế hoạch, xác nhận nhật ký, gọi AI hoặc cộng điểm. Mỗi tài khoản chỉ xem và đánh dấu thông báo của chính mình.</p></details>
  </section>
</template>
<style scoped>
.notification-center { display:grid;gap:1rem;max-width:1360px;margin:auto;min-width:0;color:#24344e; }.center-heading,.heading-actions { display:flex;align-items:center;justify-content:space-between;gap:.8rem;flex-wrap:wrap; }h2,h3,h4,p { margin:0; }h2 { font-size:1.9rem; }h3 { font-size:1.15rem;margin:0 0 .7rem; }h4 { font-size:1rem; }.center-heading p { color:#64748b;margin-top:.4rem; }
button { border:1px solid #cbd8e9;border-radius:7px;padding:.6rem .8rem;background:#fff;color:#2452b8;font:inherit;font-size:.85rem;cursor:pointer; }button:disabled { opacity:.55;cursor:default; }.filter-card { display:grid;gap:1rem;padding:1rem;border:1px solid #dce4f0;border-radius:12px;background:#fff;box-shadow:0 3px 10px #243b6407; }.filter-tabs { display:flex;flex-wrap:wrap;gap:.2rem;width:fit-content;background:#f1f5fb;border-radius:9px;padding:.2rem; }.filter-tabs button { border:0;background:transparent;color:#41536f;font-weight:650; }.filter-tabs button[aria-selected='true'] { color:#fff;background:#2452b8; }.filter-tabs span { display:inline-block;margin-left:.35rem;padding:.05rem .4rem;border-radius:20px;background:#e4edff;color:#2452b8; }
.filter-fields { display:flex;align-items:end;gap:1rem;flex-wrap:wrap; }.filter-fields label { display:grid;gap:.4rem;min-width:210px;flex:1;font-size:.82rem;font-weight:600;color:#52627a; }.filter-fields .search-field { flex:2; }input,select { width:100%;min-width:0;box-sizing:border-box;border:1px solid #cbd8e9;border-radius:7px;padding:.7rem;background:#fff;color:#344560;font:inherit; }.list-caption { color:#52627a;font-size:.88rem; }.muted,.group-count,.center-help { color:#64748b;font-size:.81rem;line-height:1.6; }.date-section + .date-section { margin-top:1.2rem; }
.notice-card { display:flex;align-items:start;gap:.9rem;padding:1rem;margin:.65rem 0;background:#fff;border:1px solid #dce4f0;border-left:4px solid #dce4f0;border-radius:10px; }.notice-card.unread { background:#f0f6ff;border-left-color:#2c63d5; }.notice-icon { flex-shrink:0;display:grid;place-items:center;width:42px;height:42px;border-radius:9px;background:#edf2fb;color:#42649a; }.notice-icon svg { width:27px;height:27px; }.notice-icon.requests { background:#f0e8ff;color:#7b39c5; }.notice-icon.weekly { background:#e2edff;color:#2452b8; }.notice-icon.guidance { background:#dff5f5;color:#16838b; }.notice-card.warning .notice-icon { background:#fff2da;color:#b8750c; }.notice-card.danger .notice-icon { background:#ffe6eb;color:#bd2941; }.notice-card.success .notice-icon { background:#e5f7ee;color:#24845a; }
.notice-content { flex:1;min-width:0; }.notice-title { display:flex;flex-wrap:wrap;align-items:center;gap:.45rem .65rem; }.category-chip { background:#e4edff;color:#2452b8;font-size:.74rem;padding:.15rem .45rem;border-radius:7px;white-space:nowrap; }.category-chip.requests { background:#ede2ff;color:#793db8; }.category-chip.guidance { background:#d9f3f3;color:#157b82; }.warning .category-chip { background:#ffeac4;color:#925a04; }.danger .category-chip { background:#ffe2e7;color:#af2840; }.preview { display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow:hidden;margin:.5rem 0;line-height:1.6;font-size:.9rem;color:#41536d;overflow-wrap:anywhere; }.notice-detail,.notice-history { display:inline-block;vertical-align:top;margin:.3rem 1rem .15rem 0;font-size:.82rem;max-width:100%; }summary { cursor:pointer;color:#2452b8; }.notice-detail[open],.notice-history[open] { display:block; }.notice-detail p,.notice-history p { white-space:pre-wrap;overflow-wrap:anywhere;line-height:1.6;margin:.5rem 0; }.notice-history ul { list-style:none;margin:.5rem 0 0;padding:0; }.notice-history li { border-top:1px solid #dce4f0;padding:.75rem 0; }.older-status { margin-left:.7rem;font-size:.75rem;color:#64748b; }.older-actions { display:flex;gap:.5rem;flex-wrap:wrap; }
.notice-right { flex:0 0 290px;display:grid;gap:.8rem; }.notice-time { display:flex;align-items:center;justify-content:space-between;gap:.5rem;color:#64748b;font-size:.8rem; }.unread-dot { height:9px;width:9px;border-radius:50%;background:#2670df;flex-shrink:0; }.read-label { font-size:.75rem;color:#7c8ba1; }.notice-actions { display:flex;align-items:center;gap:.6rem;flex-wrap:wrap;justify-content:flex-end; }.primary { color:#fff;background:#2452b8;border-color:#2452b8; }.read-action { padding:.5rem .3rem;border:0;background:transparent; }.success-message,.error-message,.empty { padding:.85rem 1rem;border-radius:8px;font-size:.86rem;line-height:1.6; }.success-message { background:#ecfaf2;color:#237650; }.error-message { background:#fff0f2;color:#b12d46; }.empty { padding:1.5rem;background:#fff;border:1px dashed #dce4f0;color:#64748b;text-align:center; }.empty p { margin:.5rem 0; }.load-more { justify-self:center; }.center-help p { margin:.5rem 0; }.center-help summary { color:#64748b; }
button:focus-visible,input:focus-visible,select:focus-visible,summary:focus-visible { outline:3px solid #93b4fb;outline-offset:3px; }
@media(max-width:1100px) { .notice-right { flex-basis:210px; }.notice-actions { justify-content:start; } }
@media(max-width:700px) { .notice-card { flex-wrap:wrap;padding:.85rem;gap:.65rem; }.notice-icon { width:32px;height:32px; }.notice-icon svg { width:22px;height:22px; }.notice-content { flex-basis:calc(100% - 50px); }.notice-right { flex-basis:100%;padding-left:calc(32px + .65rem);box-sizing:border-box; }.notice-time { flex-wrap:wrap; }.heading-actions { width:100%;justify-content:start; }.filter-fields label { flex-basis:100%;min-width:0; }.filter-tabs { width:100%;box-sizing:border-box; }.filter-tabs button { flex:1;padding:.6rem .3rem;font-size:.8rem; }.list-caption span { display:block;margin-top:.3rem; } }
</style>
