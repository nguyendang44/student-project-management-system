<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import ListSearch from '../components/ListSearch.vue'
import { useListSearch } from '../composables/useListSearch'
import { optionalProjectHub } from '../features/projectHub/projectHub.context'
import { dayText, percentText, projectStatus, remainingDays } from '../features/projectHub/projectHub.presentation'
import { milestoneCriteriaApi, type MilestoneAssessmentSummary } from '../features/progress/milestoneCriteria.api'
import { projectProgressApi, type MilestoneV07 } from '../features/progress/projectProgress.api'
import { useAuthStore } from '../stores/auth'
const hub = optionalProjectHub()!
const { projects, projectId, project, loading, busy } = hub
const auth = useAuthStore(), router = useRouter()
const { listQuery, canSearch, filterList } = useListSearch(true)
const summaries = ref<Record<string, MilestoneAssessmentSummary>>({}), failures = ref<Record<string, boolean>>({})
const milestoneRows = ref<MilestoneV07[]>([]), detailError = ref(''), detailLoading = ref(false), status = ref('all'), page = ref(1)
const filtered = computed(() => filterList(projects.value).filter(p => status.value === 'all' || p.status === status.value))
const pages = computed(() => Math.max(1, Math.ceil(filtered.value.length / 10)))
const visible = computed(() => filtered.value.slice((page.value - 1) * 10, page.value * 10))
const summary = computed(() => summaries.value[projectId.value])
const isActive = computed(() => project.value && !['COMPLETED','CANCELLED'].includes(project.value.status))
const days = computed(() => remainingDays(project.value?.deadlineAt ?? null))
const waiting = computed(() => milestoneRows.value.filter(m => m.status === 'SUBMITTED' || m.proposalStatus === 'PENDING_REVIEW').length)
let controller: AbortController | undefined, disposed = false, detailSequence = 0
async function loadSummaries() {
  controller?.abort(); const request = new AbortController(); controller = request
  const ids = [...new Set([...visible.value.map(p => p.id), projectId.value].filter(Boolean))]
  let index = 0
  await Promise.all(Array.from({ length: Math.min(4,ids.length) }, async () => {
    while (index < ids.length) {
      const id = ids[index++]!
      try { const value = await milestoneCriteriaApi.summary(id, request.signal); if (!disposed && !request.signal.aborted) { summaries.value[id] = value; delete failures.value[id] } }
      catch { if (!disposed && !request.signal.aborted) { delete summaries.value[id]; failures.value[id] = true } }
    }
  }))
}
async function loadSelected() {
  const id = projectId.value, version = ++detailSequence; milestoneRows.value = []; detailError.value = ''; detailLoading.value = !!id
  if (!id) return
  try { const rows = await projectProgressApi.milestones(id); if (!disposed && version === detailSequence && id === projectId.value) milestoneRows.value = rows }
  catch (e) { if (!disposed && version === detailSequence) detailError.value = e instanceof Error ? e.message : 'Chưa tải được Milestone.' }
  finally { if (!disposed && version === detailSequence) detailLoading.value = false }
}
async function refresh() { await hub.refresh(); await Promise.all([loadSummaries(),loadSelected()]) }
function open(id: string, tab = 'milestones') { if (!busy.value) void router.push({ path:'/project-hub',query:{ projectId:id,tab } }) }
watch([status,listQuery],()=>{page.value=1})
watch(pages,count=>{page.value=Math.min(page.value,count)})
watch(() => [projectId.value, visible.value.map(p=>p.id).join(',')], () => { void loadSummaries() })
watch(projectId,loadSelected)
onMounted(() => { void loadSummaries(); void loadSelected() })
onUnmounted(()=>{disposed=true;controller?.abort();detailSequence++})
</script>
<template>
  <section class="ph-overview">
    <div class="ph-metrics">
      <div><span>Tiến độ được tính</span><strong>{{ percentText(summary?.confirmedPercent) }}</strong></div>
      <div><span>Milestone đã duyệt</span><strong>{{ project ? `${project.approvedCount}/${project.milestoneCount}` : '—' }}</strong></div>
      <div><span>Chờ xử lý</span><strong>{{ detailError || detailLoading ? '—' : waiting }}</strong></div>
      <div><span>{{ !isActive ? 'Hạn hoàn thành' : days != null && days < 0 ? 'Đã quá hạn' : 'Còn lại' }}</span><strong>{{ !isActive ? dayText(project?.deadlineAt) : days == null ? 'Chưa đặt hạn' : `${Math.abs(days)} ngày` }}</strong></div>
    </div>
    <p v-if="summary?.deadlineWarning" class="ph-warning" :class="summary.deadlineWarning.level" role="status">{{ summary.deadlineWarning.message }} <button @click="open(projectId)">Xem chi tiết →</button></p>
    <p v-if="failures[projectId] || detailError" class="ph-error" role="alert">{{ detailError || 'Chưa tải được tiến độ được tính. Bấm Làm mới để thử lại.' }}</p>
    <article class="ph-card">
      <div class="ph-heading"><h3>{{ auth.role === 'Student' ? 'Đồ án của bạn' : 'Dự án đang theo dõi' }} <span class="ph-count">{{ projects.length }}</span></h3><div class="ph-actions"><label class="ph-inline">Tình trạng<select v-model="status" aria-label="Lọc tình trạng dự án"><option value="all">Tất cả tình trạng</option><option v-for="s in ['REGISTERED','IN_PROGRESS','DRAFT','COMPLETED','CANCELLED']" :key="s" :value="s">{{ projectStatus(s) }}</option></select></label><button :disabled="loading || busy" @click="refresh">Làm mới</button></div></div>
      <ListSearch v-if="canSearch" v-model="listQuery" :items="projects" label="Tìm đồ án hoặc sinh viên" />
      <div class="table-scroller"><table class="ph-table"><thead><tr><th>Đồ án</th><th>Sinh viên</th><th>Tiến độ được tính</th><th>Hạn hoàn thành</th><th>Tình trạng</th><th>Thao tác</th></tr></thead><tbody>
        <tr v-for="p in visible" :key="p.id" :class="{ selected:p.id === projectId }"><td><strong>{{ p.topicTitle }}</strong><small>GV: {{ p.lecturerName }}</small></td><td>{{ p.studentName }}</td>
          <td><template v-if="summaries[p.id]?.confirmedPercent != null"><div class="ph-progress-line"><div class="ph-track" role="progressbar" :aria-label="`Tiến độ ${p.topicTitle}`" :aria-valuenow="summaries[p.id]!.confirmedPercent!" aria-valuemin="0" aria-valuemax="100"><span :style="{width:summaries[p.id]!.confirmedPercent+'%'}" /></div>{{ percentText(summaries[p.id]?.confirmedPercent) }}</div></template><small v-else>{{ failures[p.id] ? 'Chưa tải được' : summaries[p.id] ? 'Chưa có kế hoạch được xác nhận' : 'Đang tải…' }}</small></td>
          <td>{{ dayText(p.deadlineAt) }}</td><td><span class="ph-badge" :class="summaries[p.id]?.deadlineWarning?.level ?? p.status">{{ summaries[p.id]?.deadlineWarning?.level === 'danger' ? 'Quá hạn' : summaries[p.id]?.deadlineWarning?.level === 'warning' ? 'Cần chú ý' : projectStatus(p.status) }}</span></td>
          <td><button :disabled="busy" @click="open(p.id)">{{ !p.milestoneCount && ['Lecturer','Student'].includes(auth.role ?? '') ? 'Lập kế hoạch →' : 'Mở dự án →' }}</button></td></tr>
        <tr v-if="!visible.length"><td colspan="6" class="ph-empty">{{ loading ? 'Đang tải đồ án…' : projects.length ? 'Không có đồ án phù hợp.' : 'Chưa có đồ án trong phạm vi của bạn.' }}</td></tr>
      </tbody></table></div>
      <nav v-if="pages > 1" class="ph-pagination" aria-label="Trang danh sách đồ án"><button aria-label="Trang trước" :disabled="page <= 1" @click="page--">‹</button>Trang {{ page }}/{{ pages }}<button aria-label="Trang sau" :disabled="page >= pages" @click="page++">›</button></nav>
    </article>
    <div v-if="project" class="ph-overview-bottom">
      <article class="ph-card"><div class="ph-heading"><h3>Kế hoạch thực hiện</h3><button @click="open(projectId)">{{ !project.milestoneCount ? 'Lập kế hoạch →' : 'Điều chỉnh lịch →' }}</button></div><div class="ph-calendar"><div><strong>{{ dayText(project.startAt) }}</strong><small>Bắt đầu</small></div><span>→</span><div><strong>{{ dayText(project.deadlineAt) }}</strong><small>Hoàn thành dự kiến</small></div></div><p v-if="!project.milestoneCount" class="ph-hint">Chưa lập kế hoạch Milestone cho đồ án này.</p></article>
      <article class="ph-card"><h3>Việc cần xử lý</h3><p v-if="detailError" class="ph-hint">Chưa tải được danh sách Milestone.</p><p v-else-if="detailLoading" class="ph-hint">Đang tải Milestone…</p><template v-else><p>{{ waiting }} Milestone chờ duyệt kế hoạch hoặc kết quả</p><p>{{ milestoneRows.filter(m=>m.isOverdue && m.status !== 'APPROVED').length }} Milestone quá hạn</p></template><button @click="open(projectId,waiting ? 'milestones' : 'progress')">Xem và xử lý →</button></article>
    </div>
  </section>
</template>
