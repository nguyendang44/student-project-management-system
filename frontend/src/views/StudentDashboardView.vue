<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import AppIcon from '../components/AppIcon.vue'
import type { DashboardV08 } from '../features/v08/v08.api'
import type { StudentDashboardAction, StudentDashboardCalendarItem } from '../features/dashboard/studentDashboard.types'
const props = defineProps<{ data: DashboardV08 | null; loading: boolean; error: string; refreshedAt: Date | null }>()
const emit = defineEmits<{ refresh: [] }>()
const route = useRoute()
const overview = computed(() => props.data?.studentOverview)
const selectedId = ref('')
const rows = computed(() => overview.value?.projects ?? [])
watch([rows, () => route.query.projectId], ([next, wanted], previous) => {
  const requested = typeof wanted === 'string' ? wanted : ''
  if (requested && requested !== previous?.[1] && next.some(p => p.projectId === requested)) selectedId.value = requested
  else if (!next.some(p => p.projectId === selectedId.value)) selectedId.value = next.find(p => p.projectId === requested)?.projectId || next[0]?.projectId || ''
}, { immediate: true })
const project = computed(() => rows.value.find(p => p.projectId === selectedId.value))
const tasksShown = ref(4)
watch(selectedId, () => { tasksShown.value = 4 })
const fmt = (value: string | Date | null | undefined, withTime = false) => {
  if (!value) return 'Chưa đặt'
  const date = new Date(typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value) ? `${value}T00:00:00+07:00` : value)
  return Number.isNaN(date.getTime()) ? 'Chưa có dữ liệu' : new Intl.DateTimeFormat('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh', day: '2-digit', month: '2-digit', year: 'numeric',
    ...(withTime ? { hour: '2-digit', minute: '2-digit', hour12: false } as const : {}),
  }).format(date)
}
const pct = (value: number | null | undefined) => value == null ? '—' : `${value.toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%`
const bar = computed(() => Math.max(0, Math.min(100, project.value?.percent ?? 0)))
const progressTo = (milestoneId?: string | null, tab = 'progress') => ({ path: '/project-hub', query: { projectId: selectedId.value, tab, milestoneId: milestoneId || undefined } })
const weeklyTo = computed(() => ({ path: '/ai-analysis', query: { projectId: selectedId.value, tab: 'weekly' } }))
function actionTo(action: StudentDashboardAction) {
  if (action.kind === 'weekly') return weeklyTo.value
  if (action.kind === 'guidance-revision') return { path: '/guidance', query: { projectId: selectedId.value, entryId: action.entryId, tab: 'history' } }
  return progressTo(action.milestoneId, ['plan', 'plan-revision'].includes(action.kind) ? 'milestones' : 'progress')
}
function actionLabel(kind: StudentDashboardAction['kind']) {
  return kind === 'weekly' ? 'Nộp báo cáo' : kind === 'guidance-revision' ? 'Xem nhật ký' : kind === 'plan' || kind === 'plan-revision' ? 'Xem kế hoạch' : kind === 'revision' ? 'Chỉnh sửa' : 'Tiếp tục'
}
function calendarTo(item: StudentDashboardCalendarItem) {
  return item.kind === 'guidance' ? { path: '/guidance', query: { projectId: selectedId.value, entryId: item.entryId, tab: 'history' } } : progressTo(item.milestoneId, 'milestones')
}
const feedbackTo = computed(() => {
  const feedback = project.value?.latestFeedback
  return feedback?.kind === 'guidance'
    ? { path: '/guidance', query: { projectId: selectedId.value, entryId: feedback.entryId, tab: 'history' } }
    : progressTo(feedback?.milestoneId, 'progress')
})
const warningText = computed(() => {
  const warning = project.value?.warning
  if (!warning) return ''
  if (warning.code === 'OVERDUE') return `Đã quá hạn ${Math.abs(warning.daysRemaining)} ngày · Tiến độ được ghi nhận chưa đạt 100%.`
  if (warning.code === 'DUE_TODAY') return 'Đến hạn hôm nay · Kiểm tra các công việc chưa hoàn thành.'
  if (warning.level === 'info') return 'Chưa đủ dữ liệu tiến độ để đánh giá nguy cơ trễ hạn.'
  return `Nguy cơ trễ hạn · Còn ${warning.daysRemaining} ngày đến hạn hoàn thành.`
})
const kpis = computed(() => [
  { id: 'progress', icon: 'statistics', value: pct(project.value?.percent), label: 'Tiến độ đồ án', to: progressTo() },
  { id: 'milestones', icon: 'projectshub', value: project.value?.openMilestones ?? '—', label: 'Milestone chưa hoàn thành', to: progressTo(undefined, 'milestones') },
  { id: 'weekly', icon: 'reports', value: project.value?.weeklyReportCount ?? '—', label: 'Báo cáo tuần này đã nộp', to: weeklyTo.value },
  { id: 'revisions', icon: 'evaluations', value: project.value?.revisionCount ?? '—', label: 'Nội dung cần chỉnh sửa', to: '#student-actions' },
])
</script>
<template>
  <section class="student-dashboard" aria-label="Dashboard sinh viên" :aria-busy="loading">
    <header class="sd-heading">
      <div><h2>Tổng quan đồ án</h2><p>Theo dõi tiến độ và công việc cần làm của bạn.</p></div>
      <div class="sd-heading-tools"><span>{{ fmt(refreshedAt ?? new Date()) }}</span><button type="button" class="sd-button" :disabled="loading" @click="emit('refresh')"><AppIcon name="automation" :size="16" />{{ loading ? 'Đang tải…' : 'Làm mới' }}</button></div>
    </header>
    <p v-if="error" class="sd-alert" role="alert">{{ error }}<span v-if="data"> Đang giữ số liệu tải thành công gần nhất.</span><button v-else class="sd-text-button" :disabled="loading" @click="emit('refresh')">Thử lại</button></p>
    <div v-if="!data && loading" class="sd-loading" role="status">Đang tải tiến độ và công việc của bạn…</div>
    <div v-if="data && !overview" class="sd-empty sd-card" role="status"><AppIcon name="dashboard" :size="32" /><h3>Chưa tải được tổng quan sinh viên</h3><p>Cập nhật backend rồi bấm Làm mới để xem dữ liệu của bạn.</p><RouterLink to="/project-hub" class="sd-link">Mở đồ án →</RouterLink></div>
    <template v-else-if="overview">
      <div v-if="!rows.length" class="sd-empty sd-card"><AppIcon name="topicshub" :size="38" /><h3>Bạn chưa có đồ án</h3><p>Đăng ký đề tài và xác nhận giảng viên để bắt đầu theo dõi tiến độ.</p><RouterLink to="/topic-hub" class="sd-button primary">Xem đề tài và đăng ký →</RouterLink></div>
      <template v-else-if="project">
        <label v-if="rows.length > 1" class="sd-project-select">Đồ án đang xem<select v-model="selectedId" aria-label="Đồ án đang xem"><option v-for="row in rows" :key="row.projectId" :value="row.projectId">{{ row.title }}{{ row.isActive ? '' : ' · Đã đóng' }}</option></select></label>
        <div class="sd-kpis">
          <component :is="card.id === 'revisions' ? 'a' : 'RouterLink'" v-for="card in kpis" :key="card.id" :to="card.id === 'revisions' ? undefined : card.to" :href="card.id === 'revisions' ? '#student-actions' : undefined" class="sd-kpi" :class="card.id">
            <span class="sd-kpi-icon"><AppIcon :name="card.icon" :size="26" /></span><span><strong>{{ card.value }}</strong><span class="sd-kpi-label">{{ card.label }}</span></span>
          </component>
        </div>
        <div class="sd-overview-grid">
          <section class="sd-card sd-project-card">
            <header class="sd-card-heading"><AppIcon name="projectshub" /><h3>Đồ án của tôi</h3><span v-if="!project.isActive" class="sd-status">{{ project.status === 'CANCELLED' ? 'Đã hủy' : 'Đã đóng' }}</span></header>
            <h4>{{ project.title }}</h4><p class="sd-lecturer"><AppIcon name="profile" :size="16" />Giảng viên hướng dẫn: <strong>{{ project.lecturerName }}</strong></p>
            <dl class="sd-project-dates"><div><dt>Ngày bắt đầu</dt><dd>{{ fmt(project.startAt) }}</dd></div><div><dt>Hạn hoàn thành</dt><dd>{{ fmt(project.deadlineAt) }}</dd></div></dl>
            <div class="sd-progress-label"><strong>Tiến độ được ghi nhận</strong><b>{{ pct(project.percent) }}</b></div>
            <progress v-if="project.percent != null" :value="bar" max="100" aria-label="Tiến độ đồ án được ghi nhận từ bằng chứng và đánh giá"></progress>
            <div v-else class="sd-progress-unknown" aria-hidden="true"></div>
            <p class="sd-muted">{{ project.percent == null ? 'Chưa đủ kế hoạch hoặc bằng chứng để tính tiến độ.' : project.percent >= 100 ? 'Đã đạt đủ tiến độ được tính từ bằng chứng và đánh giá.' : `Còn ${pct(Math.max(0, 100 - project.percent))} chưa được ghi nhận hoàn thành.` }}</p>
            <p v-if="warningText" class="sd-warning" :class="project.warning?.level" role="status"><AppIcon name="errors" :size="18" />{{ warningText }}</p>
            <div class="sd-project-actions"><RouterLink :to="progressTo(project.nextMilestoneId)" class="sd-button primary">{{ project.isActive ? 'Tiếp tục công việc →' : 'Xem tiến độ →' }}</RouterLink><RouterLink :to="progressTo(undefined, 'milestones')" class="sd-link">Xem kế hoạch</RouterLink></div>
          </section>
          <section id="student-actions" class="sd-card sd-actions-card">
            <header class="sd-card-heading"><AppIcon name="evaluations" /><h3>Việc cần làm ngay</h3><span class="sd-count">{{ project.actions.length }}</span></header>
            <div v-if="!project.actions.length" class="sd-inline-empty"><AppIcon name="evaluations" :size="30" /><p>{{ project.isActive ? 'Chưa có việc cần xử lý theo dữ liệu hiện có.' : 'Đồ án đã đóng. Bạn có thể xem lại kế hoạch và góp ý.' }}</p></div>
            <ul v-else class="sd-task-list"><li v-for="task in project.actions.slice(0, tasksShown)" :key="`${task.kind}:${task.id}`">
              <span class="sd-task-icon" :class="task.kind"><AppIcon :name="task.kind === 'weekly' ? 'reports' : task.kind === 'guidance-revision' ? 'guidance' : 'projectshub'" :size="21" /></span>
              <div><strong>{{ task.title }}</strong><p>{{ task.detail }}</p><time v-if="task.deadlineAt" :datetime="task.deadlineAt">Hạn {{ fmt(task.deadlineAt) }}</time></div><RouterLink :to="actionTo(task)" class="sd-link">{{ actionLabel(task.kind) }} →</RouterLink>
            </li></ul>
            <button v-if="project.actions.length > tasksShown" type="button" class="sd-text-button sd-more" @click="tasksShown += 6">Xem thêm {{ Math.min(6, project.actions.length - tasksShown) }} công việc</button>
            <p v-if="!overview.weeklyReportsAvailable" class="sd-muted">Chưa tải được dữ liệu báo cáo tuần; số lượng báo cáo đang để trống.</p>
          </section>
        </div>
        <div class="sd-bottom-grid">
          <section class="sd-card">
            <header class="sd-card-heading"><AppIcon name="periods" /><h3>Lịch sắp tới</h3><span class="sd-period">7 ngày tới</span></header>
            <div v-if="!project.upcoming.length" class="sd-inline-empty"><AppIcon name="periods" :size="38" /><h4>Chưa có lịch sắp tới</h4><p>Các hạn Milestone và công việc từ nhật ký sẽ hiển thị tại đây.</p></div>
            <ul v-else class="sd-calendar-list"><li v-for="item in project.upcoming.slice(0, 8)" :key="`${item.kind}:${item.id}`"><AppIcon :name="item.kind === 'guidance' ? 'guidance' : 'periods'" :size="19" /><div><RouterLink :to="calendarTo(item)">{{ item.title }}</RouterLink><small>{{ item.kind === 'project' ? 'Đồ án' : item.kind === 'milestone' ? 'Milestone' : 'Công việc từ nhật ký' }} · {{ fmt(item.at) }}</small></div></li></ul>
            <p v-if="project.upcoming.length > 8" class="sd-muted">Hiển thị 8/{{ project.upcoming.length }} hạn gần nhất. Mở kế hoạch và nhật ký để xem thêm.</p>
            <RouterLink :to="{ path: '/guidance', query: { projectId: selectedId } }" class="sd-link sd-card-footer">Xem nhật ký hướng dẫn →</RouterLink>
          </section>
          <section class="sd-card sd-feedback-card">
            <header class="sd-card-heading"><AppIcon name="guidance" /><h3>Góp ý gần nhất</h3></header>
            <div v-if="project.latestFeedback" class="sd-feedback">
              <span class="sd-avatar">GV</span><div><div class="sd-feedback-meta"><strong>{{ project.latestFeedback.lecturerName }}</strong><time :datetime="project.latestFeedback.at">{{ fmt(project.latestFeedback.at, true) }}</time></div><small>{{ project.latestFeedback.kind === 'guidance' ? 'Nhật ký hướng dẫn' : 'Nhận xét kết quả Milestone' }}</small><p>{{ project.latestFeedback.text }}</p></div>
            </div>
            <div v-else class="sd-inline-empty"><AppIcon name="guidance" :size="32" /><h4>Chưa có góp ý được lưu</h4><p>Phản hồi từ nhật ký hướng dẫn và kết quả Milestone sẽ hiển thị tại đây.</p></div>
            <RouterLink v-if="project.latestFeedback" :to="feedbackTo" class="sd-link sd-card-footer">Xem góp ý →</RouterLink>
          </section>
        </div>
        <footer class="sd-page-footer"><span>Tuần báo cáo {{ fmt(overview.weekStart) }} – {{ fmt(overview.weekEnd) }}</span><span v-if="refreshedAt">Dữ liệu tải lúc {{ fmt(refreshedAt, true) }}</span></footer>
      </template>
    </template>
  </section>
</template>
<style scoped src="../styles/studentDashboard.css"></style>
