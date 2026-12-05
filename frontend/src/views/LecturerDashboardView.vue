<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import ListSearch from '../components/ListSearch.vue'
import { matchesListSearch } from '../utils/listSearch'
import type { DashboardV08, LecturerDashboardWork, ProjectDeadlineSchedule } from '../features/v08/v08.api'
const props = defineProps<{ data: DashboardV08 | null; loading: boolean; error: string; refreshedAt: Date | null }>()
const emit = defineEmits<{ refresh: [] }>()
const query = ref(''), status = ref('all'), limit = ref(8)
const overview = computed(() => props.data?.lecturerOverview)
const fmt = (value: string | Date) => new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', day: '2-digit', month: '2-digit', year: 'numeric' }).format(new Date(value))
const today = computed(() => fmt(props.refreshedAt ?? new Date()))
const pct = (value: number | null) => value == null ? 'Chưa có dữ liệu' : value.toLocaleString('vi-VN', { maximumFractionDigits: 1 }) + '%'
const bar = (value: number | null) => Math.max(0, Math.min(100, value ?? 0))
const progressTo = (projectId: string) => ({ path: '/project-hub', query: { tab: 'progress', projectId } })
function state(row: ProjectDeadlineSchedule) {
  if (row.percent === 100) return 'complete'
  if (row.warning?.code === 'OVERDUE') return 'overdue'
  if (row.warning?.code === 'DUE_TODAY') return 'today'
  if (row.warning && ['warning', 'danger'].includes(row.warning.level)) return 'risk'
  if (row.percent == null || !row.startAt || !row.deadlineAt || row.warning?.level === 'info') return 'unknown'
  if (new Date(row.startAt).getTime() > Date.now()) return 'planned'
  return 'normal'
}
function label(row: ProjectDeadlineSchedule) {
  switch (state(row)) {
    case 'complete': return 'Đã hoàn thành'
    case 'overdue': return row.warning ? `Quá hạn ${Math.abs(row.warning.daysRemaining)} ngày` : 'Quá hạn'
    case 'today': return 'Đến hạn hôm nay'
    case 'risk': return 'Nguy cơ trễ hạn'
    case 'unknown': return 'Cần bổ sung dữ liệu'
    case 'planned': return 'Chưa bắt đầu'
    default: return 'Theo kịp kế hoạch'
  }
}
const projects = computed(() => {
  const unique = [...new Map((props.data?.schedules ?? []).map(p => [p.projectId, p])).values()]
  const priority: Record<string, number> = { overdue: 0, today: 1, risk: 2, unknown: 3, planned: 4, normal: 5, complete: 6 }
  return unique.sort((a, b) => priority[state(a)]! - priority[state(b)]! ||
    (a.deadlineAt ? Date.parse(a.deadlineAt) : Infinity) - (b.deadlineAt ? Date.parse(b.deadlineAt) : Infinity) || a.title.localeCompare(b.title, 'vi'))
})
const attention = computed(() => projects.value.filter(p => ['overdue', 'today', 'risk'].includes(state(p))).length)
const stateRows = computed(() => projects.value.filter(p => status.value === 'all' ||
  (status.value === 'attention' ? ['overdue', 'today', 'risk'].includes(state(p)) : state(p) === status.value)))
const filtered = computed(() => stateRows.value.filter(p => matchesListSearch({ ...p, stateLabel: label(p) }, query.value)))
watch([query, status], () => { limit.value = 8 })
const capacity = computed(() => overview.value?.capacity)
const capacityPercent = computed(() => capacity.value?.maxStudents ? bar(capacity.value.currentStudents / capacity.value.maxStudents * 100) : 0)
const remaining = computed(() => capacity.value?.maxStudents == null ? null : capacity.value.maxStudents - capacity.value.currentStudents)
const paths: Record<string, string[]> = {
  projects: ['m3 7 9-5 9 5-9 5-9-5Z', 'm3 12 9 5 9-5', 'm3 17 9 5 9-5'],
  reviews: ['M9 5H5v17h14V5h-4', 'M9 3h6v5H9z', 'm8 15 3 3 5-6'],
  weekly: ['M6 2h8l5 5v15H6z', 'M14 2v6h5', 'M9 12h7M9 16h7'],
  attention: ['m12 3 10 18H2L12 3Z', 'M12 9v5m0 3v1'],
}
const kpis = computed(() => [
  { id: 'projects', count: overview.value?.activeProjectCount ?? projects.value.length, title: 'Đồ án đang hướng dẫn', to: { path: '/project-hub', query: { tab: 'projects' } } },
  { id: 'reviews', count: overview.value?.pendingReviews ?? props.data?.pendingReviews ?? 0, title: 'Kết quả chờ đánh giá', to: { path: '/evaluations' } },
  { id: 'weekly', count: overview.value?.weeklyPending ?? null, title: 'Báo cáo tuần chưa đối chiếu', to: { path: '/ai-analysis', query: { tab: 'history' } } },
  { id: 'attention', count: attention.value, title: 'Đồ án cần chú ý', to: null },
])
const actions = computed(() => [
  { id: 'reviews', title: 'Kết quả sinh viên đã nộp', count: overview.value?.pendingReviews ?? props.data?.pendingReviews ?? 0, button: 'Đánh giá', items: overview.value?.reviews ?? [] },
  { id: 'weekly', title: 'Báo cáo tuần chưa đối chiếu', count: overview.value?.weeklyPending ?? null, button: 'Đối chiếu', items: overview.value?.weeklyItems ?? [] },
  { id: 'plans', title: 'Kế hoạch Milestone chờ duyệt', count: overview.value?.pendingPlans ?? props.data?.pendingPlans ?? 0, button: 'Xem kế hoạch', items: overview.value?.plans ?? [] },
  { id: 'guidance', title: 'Nhật ký chờ xác nhận', count: overview.value?.pendingGuidance ?? props.data?.pendingGuidance ?? 0, button: 'Xem nhật ký', items: overview.value?.guidance ?? [] },
])
function taskTo(kind: string, item: LecturerDashboardWork) {
  if (kind === 'weekly') return { path: '/ai-analysis', query: { projectId: item.projectId, tab: 'history' } }
  if (kind === 'guidance') return { path: '/guidance', query: { projectId: item.projectId, entryId: item.entryId } }
  if (kind === 'plans') return { path: '/project-hub', query: { projectId: item.projectId, milestoneId: item.milestoneId, tab: 'milestones' } }
  return { path: '/evaluations', query: { projectId: item.projectId, milestoneId: item.milestoneId } }
}
function focusAttention() {
  status.value = 'attention'; query.value = ''
  document.getElementById('lecturer-projects')?.scrollIntoView({ behavior: 'smooth', block: 'start' })
}
</script>
<template>
  <section class="lecturer-dashboard" aria-label="Dashboard giảng viên" :aria-busy="loading">
    <header class="dashboard-heading"><div><h2>Tổng quan hướng dẫn</h2><p>Theo dõi đồ án và xử lý công việc của bạn.</p></div>
      <div class="heading-tools"><span>{{ today }}</span><button type="button" :disabled="loading" @click="emit('refresh')">{{ loading ? 'Đang tải…' : 'Làm mới' }}</button></div>
    </header>
    <p v-if="error" class="alert" role="alert">{{ error }}<span v-if="data"> Đang giữ số liệu tải thành công gần nhất.</span></p>
    <p v-if="!data && loading" role="status">Đang tải dữ liệu hướng dẫn…</p>
    <template v-if="data">
      <p v-if="!overview" class="notice">Chưa có dữ liệu tổng hợp mở rộng. Cập nhật backend để xem sức chứa và báo cáo tuần chưa đối chiếu.</p>
      <div class="kpis">
        <component :is="card.to ? 'RouterLink' : 'button'" v-for="card in kpis" :key="card.id" :to="card.to || undefined" :type="card.to ? undefined : 'button'" class="kpi" :class="card.id" @click="!card.to && focusAttention()">
          <span class="kpi-icon" aria-hidden="true"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path v-for="d in paths[card.id]" :key="d" :d="d" /></svg></span>
          <span><strong>{{ card.count ?? '—' }}</strong><span class="kpi-title">{{ card.title }}</span></span>
        </component>
      </div>
      <div class="overview-grid">
        <section class="dashboard-card tasks"><h3>Việc cần xử lý</h3>
          <div v-for="action in actions" :key="action.id" class="task-group">
            <div class="task-row"><span class="task-dot" :class="action.id" aria-hidden="true"></span><strong>{{ action.title }}</strong><span class="count">{{ action.count ?? '—' }}</span>
              <RouterLink v-if="action.items.length" class="primary" :to="taskTo(action.id, action.items[0]!)">{{ action.button }}</RouterLink>
              <span v-else class="muted">{{ action.count == null ? 'Chưa có dữ liệu' : action.count ? 'Cần cập nhật dữ liệu' : 'Không có việc chờ' }}</span>
            </div>
            <details v-if="action.items.length"><summary>Xem danh sách ({{ action.items.length }}{{ action.count != null && action.count > action.items.length ? '/' + action.count : '' }})</summary>
              <ul><li v-for="item in action.items" :key="item.id || item.entryId || item.milestoneId"><RouterLink :to="taskTo(action.id, item)">{{ item.title }}</RouterLink><small>{{ item.studentName }}</small></li></ul>
              <p v-if="action.count != null && action.count > action.items.length" class="muted">Hiển thị 10 mục ưu tiên. Mở đồ án liên quan để xem thêm.</p>
            </details>
          </div>
          <p v-if="overview && overview.weeklyPending == null" class="muted">Chưa tải được báo cáo tuần và lịch sử đối chiếu. Chưa thể tính số bản chờ xử lý.</p>
        </section>
        <div class="side-cards">
          <section class="dashboard-card"><div class="card-heading"><h3>Sức chứa hướng dẫn</h3><RouterLink :to="{ path: '/lecturer-hub', query: { tab: 'capacity' } }">Quản lý sức chứa →</RouterLink></div>
            <template v-if="capacity"><p class="capacity-number"><strong>{{ capacity.currentStudents }} / {{ capacity.maxStudents ?? '—' }}</strong> sinh viên</p>
              <progress v-if="capacity.maxStudents != null && capacity.maxStudents > 0" :value="capacityPercent" max="100" aria-label="Tỷ lệ sử dụng sức chứa hướng dẫn"></progress>
              <p class="muted">{{ remaining == null ? 'Chưa đặt giới hạn hướng dẫn' : remaining < 0 ? 'Vượt giới hạn ' + Math.abs(remaining) + ' sinh viên' : remaining === 0 ? 'Đã hết suất hướng dẫn' : 'Còn ' + remaining + ' suất hướng dẫn' }}</p>
            </template><p v-else class="muted">Chưa có dữ liệu sức chứa.</p>
          </section>
          <section class="dashboard-card deadlines"><h3>Deadline trong 7 ngày tới</h3>
            <p v-if="!overview?.upcomingMilestones.length" class="muted">{{ overview ? 'Không có Milestone sắp đến hạn.' : 'Chưa có dữ liệu Milestone sắp đến hạn.' }}</p>
            <ul v-else><li v-for="item in overview.upcomingMilestones" :key="item.milestoneId"><RouterLink :to="{ path: '/project-hub', query: { tab: 'milestones', projectId: item.projectId, milestoneId: item.milestoneId } }"><span>{{ item.title }}<small>{{ item.studentName }}</small></span><time :datetime="item.deadlineAt">{{ fmt(item.deadlineAt) }}</time></RouterLink></li></ul>
          </section>
        </div>
      </div>
      <section id="lecturer-projects" class="dashboard-card projects"><div class="card-heading"><h3>Đồ án cần theo dõi</h3><RouterLink :to="{ path: '/project-hub', query: { tab: 'projects' } }">Xem tất cả {{ projects.length }} đồ án →</RouterLink></div>
        <div class="filters"><ListSearch v-model="query" :items="stateRows" label="Tìm kiếm đồ án đang hướng dẫn" placeholder="Tên sinh viên hoặc đồ án…" /><label>Tình trạng<select v-model="status" aria-label="Tình trạng"><option value="all">Tất cả tình trạng</option><option value="attention">Cần chú ý</option><option value="risk">Nguy cơ trễ hạn</option><option value="overdue">Đã quá hạn</option><option value="today">Đến hạn hôm nay</option><option value="normal">Theo kịp kế hoạch</option><option value="unknown">Cần bổ sung dữ liệu</option><option value="planned">Chưa bắt đầu</option><option value="complete">Đã hoàn thành</option></select></label></div>
        <p v-if="!projects.length" class="muted">Bạn chưa có đồ án đang hướng dẫn.</p>
        <p v-else-if="!filtered.length" class="muted" role="status">Không có đồ án phù hợp với bộ lọc.</p>
        <div v-if="filtered.length" class="project-table"><table><thead><tr><th>Đồ án / Sinh viên</th><th>Tiến độ</th><th>Hạn hoàn thành</th><th>Tình trạng</th><th>Thao tác</th></tr></thead><tbody>
          <tr v-for="row in filtered.slice(0, limit)" :key="row.projectId"><td><strong>{{ row.title }}</strong><small>{{ row.studentName || 'Chưa có tên sinh viên' }}</small></td>
            <td class="percent"><span>{{ pct(row.percent) }}</span><progress v-if="row.percent != null" :value="bar(row.percent)" max="100" :aria-label="'Tiến độ ' + row.title"></progress></td>
            <td>{{ row.deadlineAt ? fmt(row.deadlineAt) : 'Chưa đặt' }}</td><td><span class="badge" :class="state(row)" :title="row.warning?.message">{{ label(row) }}</span></td><td><RouterLink :to="progressTo(row.projectId)">Xem chi tiết →</RouterLink></td></tr>
        </tbody></table></div>
        <button v-if="filtered.length > limit" type="button" @click="limit += 8">Hiện thêm đồ án ({{ limit }}/{{ filtered.length }})</button>
        <details class="explanation"><summary>Cách hiểu tiến độ và cảnh báo</summary><p>Tiến độ dựa trên đầu việc và quyết định giảng viên. Cảnh báo so sánh với thời gian kế hoạch là ước tính, không tự kết luận sinh viên làm sai hoặc nộp file trễ. Mỗi đồ án chỉ được đếm một lần; quá hạn và đến hạn hôm nay hiển thị đỏ, nguy cơ trễ hạn hiển thị vàng.</p><p>Báo cáo tuần chưa đối chiếu là bản nộp chưa có kết quả đối chiếu đã lưu gắn với chính bản đó, không giới hạn riêng tuần hiện tại. Danh sách công việc chỉ hiển thị dữ liệu của các đồ án đang hướng dẫn.</p></details>
      </section>
      <p v-if="refreshedAt" class="updated">Số liệu cập nhật lúc {{ refreshedAt.toLocaleTimeString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour12: false }) }} · Tự làm mới mỗi 60 giây</p>
    </template>
  </section>
</template>
<style scoped>
.lecturer-dashboard { display:grid;gap:1.15rem;max-width:1400px;margin:auto;min-width:0;color:#24344e; }
.dashboard-heading,.heading-tools,.card-heading { display:flex;justify-content:space-between;align-items:center;gap:1rem;flex-wrap:wrap; }
h2,h3,p { margin:0; } h2 { font-size:1.8rem;letter-spacing:-.03em; } h3 { font-size:1.1rem; } .dashboard-heading p { margin-top:.4rem;color:#64748b; } .heading-tools { font-size:.9rem;color:#64748b; }
a { color:#2452b8;text-decoration:none; } a:hover { text-decoration:underline; } button { cursor:pointer;font:inherit;border:1px solid #cdd9eb;border-radius:7px;padding:.55rem .8rem;background:#fff;color:#2452b8; } button:disabled { opacity:.6;cursor:wait; }
.kpis { display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:1rem; }.kpi { display:flex;align-items:center;gap:1rem;padding:1.1rem;border:1px solid #dce4f0;border-radius:11px;background:#fff;color:#24344e;box-shadow:0 3px 10px #243b6407;text-align:left;text-decoration:none;font:inherit; }
.kpi:hover { border-color:#9cb5e9;text-decoration:none; } .kpi strong { display:block;font-size:1.8rem;line-height:1.2; }.kpi-title { display:block;margin-top:.35rem;font-size:.85rem;line-height:1.5; }
.kpi-icon { display:grid;place-items:center;flex-shrink:0;width:44px;height:44px;background:#edf3ff;color:#2452b8;border-radius:9px; }.kpi-icon svg { width:27px;height:27px; }.reviews .kpi-icon { color:#7c3aed;background:#f3edff; }.weekly .kpi-icon { color:#b46b00;background:#fff4df; }.attention .kpi-icon { color:#bf3144;background:#fff0f2; }
.overview-grid { display:grid;grid-template-columns:minmax(0,1.45fr) minmax(0,1fr);gap:1rem; }.dashboard-card { min-width:0;padding:1.15rem;background:#fff;border:1px solid #dce4f0;border-radius:11px;box-shadow:0 3px 10px #243b6407; }.side-cards { display:grid;gap:1rem;align-content:start; }.card-heading a { font-size:.85rem; }.task-group { border-bottom:1px solid #e8edf5;padding:.65rem 0; }.task-group:last-of-type { border:0; }.task-row { display:flex;align-items:center;gap:.7rem;min-height:40px; }.task-row strong { flex:1;font-size:.88rem; }.task-dot { width:10px;height:10px;flex-shrink:0;border-radius:50%;background:#5283df; }.task-dot.reviews { background:#22a16f; }.task-dot.weekly { background:#8b5bd4; }.task-dot.plans { background:#df9b30; }.count { background:#edf3ff;color:#2452b8;border-radius:20px;min-width:28px;padding:.15rem .35rem;text-align:center;font-weight:650; }.primary { min-width:85px;padding:.5rem .7rem;border-radius:6px;background:#2452b8;color:#fff;text-align:center;font-size:.85rem; }
.muted,small,.updated { color:#64748b;font-size:.82rem;line-height:1.6; }small { display:block;margin-top:.2rem; }.task-group details { margin:.3rem 0 0 1.3rem; }summary { cursor:pointer;color:#5a6d8d;font-size:.83rem; } .task-group ul { margin:.5rem 0;padding-left:1.2rem; }.task-group li { padding:.3rem 0; }.capacity-number { margin:1rem 0 .55rem; }.capacity-number strong { font-size:1.6rem; } progress { display:block;width:100%;height:8px;border:0;border-radius:20px;overflow:hidden;background:#e0e7f0;appearance:none; } progress::-webkit-progress-bar { background:#e0e7f0;border-radius:20px; }progress::-webkit-progress-value { background:#2c63d5;border-radius:20px; }progress::-moz-progress-bar { background:#2c63d5;border-radius:20px; }.capacity-number + progress { margin:.5rem 0; }
.deadlines ul { list-style:none;margin:.65rem 0 0;padding:0;max-height:210px;overflow:auto; }.deadlines li + li { border-top:1px solid #edf1f6; }.deadlines a { display:flex;align-items:start;justify-content:space-between;gap:1rem;padding:.55rem 0;font-size:.85rem;color:#34455f; }.deadlines time { white-space:nowrap;font-size:.8rem; }
.filters { display:flex;align-items:start;gap:1rem;margin-top:.8rem; }.filters :deep(.list-search) { flex:1;margin:0 0 .5rem; }.filters > label { display:grid;gap:.4rem;min-width:190px;font-size:.85rem;font-weight:600;color:#42526b; }.filters select { border:1px solid #cfd9e7;border-radius:7px;padding:.65rem;background:#fff;color:#34455f;font:inherit; }.project-table { overflow:auto;max-width:100%; }.project-table table { border-collapse:collapse;width:100%;min-width:740px;font-size:.86rem; }.project-table th { background:#f3f6fb;text-align:left;color:#52627c;font-size:.8rem;padding:.75rem .65rem; }.project-table td { padding:.8rem .65rem;border-bottom:1px solid #e8edf5;vertical-align:middle; }.project-table td:first-child { width:35%; }.project-table td:first-child strong { color:#243f71; }.percent { min-width:115px; }.percent progress { margin-top:.4rem; }.badge { display:inline-block;padding:.2rem .55rem;border-radius:7px;background:#eff3f8;color:#52627c;font-size:.78rem;white-space:nowrap; }.badge.overdue,.badge.today { background:#fff0f2;color:#bb2944; }.badge.risk { background:#fff3dc;color:#9b6100; }.badge.normal,.badge.complete { background:#eaf8f1;color:#23764f; }.badge.unknown { background:#edf4ff;color:#3867a5; }.explanation { margin-top:.85rem; }.explanation p { color:#64748b;font-size:.83rem;line-height:1.65;margin-top:.5rem; }.updated { text-align:right; }.alert { padding:.8rem;border-radius:8px;background:#fff1f2;color:#b91c1c; }.notice { padding:.8rem;border-radius:8px;background:#fff8e8;color:#855b12;font-size:.85rem; }
a:focus-visible,button:focus-visible,select:focus-visible,summary:focus-visible { outline:3px solid #93b4fb;outline-offset:3px; }
@media(max-width:1100px) { .kpis { grid-template-columns:repeat(2,minmax(0,1fr)); }.overview-grid { grid-template-columns:minmax(0,1fr); }.side-cards { grid-template-columns:repeat(2,minmax(0,1fr)); } }
@media(max-width:650px) { .side-cards { grid-template-columns:minmax(0,1fr); }.dashboard-card { padding:.9rem; }.kpis { gap:.6rem; }.kpi { padding:.8rem;gap:.6rem; }.kpi-icon { width:32px;height:32px; }.kpi-icon svg { width:22px;height:22px; }.kpi strong { font-size:1.5rem; }.kpi-title { font-size:.78rem; }.filters { flex-direction:column; }.filters > label { width:100%;min-width:0; }.filters :deep(.list-search) { width:100%; }.task-row { flex-wrap:wrap; }.task-row strong { min-width:130px; }.primary { margin-left:auto; }.heading-tools { width:100%; }.updated { text-align:left; } }
</style>
