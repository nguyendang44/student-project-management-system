import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import AppLayout from '../components/AppLayout.vue'
import { modules } from './modules'
import { useAuthStore } from '../stores/auth'
const moduleRoutes: RouteRecordRaw[] = modules.map((mod): RouteRecordRaw => ['topics', 'topicregistrations', 'lecturerrequests'].includes(mod.id) ? {
  path: mod.path.slice(1), name: mod.id,
  redirect: (to) => ({ path: '/topic-hub', query: { ...to.query, tab: mod.id === 'topics' ? 'topics' : mod.id === 'lecturerrequests' ? 'requests' : 'registrations' }, hash: to.hash }),
  meta: { title: 'Đề tài và đăng ký', allowedRoles: mod.roles },
} : ['projects', 'milestones', 'progress'].includes(mod.id) ? {
  path:mod.path.slice(1),name:mod.id,
  redirect:(to) => ({ path:'/project-hub',query:{ ...to.query,tab:mod.id },hash:to.hash }),
  meta:{ title:'Dự án và tiến độ',allowedRoles:mod.roles },
} : ['lecturers', 'capacity'].includes(mod.id) ? {
  path: mod.path.slice(1), name: mod.id,
  redirect: (to) => ({ path: '/lecturer-hub', query: { ...to.query, tab: mod.id === 'lecturers' ? 'directory' : 'capacity' }, hash: to.hash }),
  meta: { title: 'Giảng viên và sức chứa', allowedRoles: mod.roles },
} : mod.id === 'github' ? {
  path: mod.path.slice(1), name: mod.id,
  redirect: (to) => ({ path: '/ai-analysis', query: { ...to.query, tab: 'repositories' } }),
  meta: { title: 'GitHub và báo cáo', allowedRoles: mod.roles },
} : ({
  path: mod.path.slice(1), name: mod.id,
  // V080_AUTOMATION_GUIDANCE
  component: mod.id === 'projectshub' ? () => import('../views/ProjectsHubView.vue')
  : mod.id === 'lecturershub' ? () => import('../views/LecturersHubView.vue')
  : mod.id === 'topicshub' ? () => import('../views/TopicsHubView.vue')
  : mod.id === 'ai' ? () => import('../views/IntegrationHubView.vue')
  : mod.id === 'gitprogress' ? () => import('../views/GitProgressV11View.vue')
    : mod.id === 'dashboard' ? () => import('../views/DashboardV08View.vue')
    : mod.id === 'notifications' ? () => import('../views/NotificationsV08View.vue')
    : mod.id === 'settings' ? () => import('../views/SystemSettingsView.vue')
    : mod.id === 'automation' ? () => import('../views/AutomationView.vue')
    : mod.id === 'audit' ? () => import('../views/AuditLogView.vue')
    : mod.id === 'errors' ? () => import('../views/SystemErrorsView.vue')
    : mod.id === 'reports' ? () => import('../views/ReportsView.vue')
    : mod.id === 'periods' ? () => import('../views/RegistrationPeriodsView.vue')
    : mod.id === 'statistics' ? () => import('../views/StatisticsView.vue')
    : mod.id === 'guidance' ? () => import('../views/GuidanceV08View.vue')
    : ['submissions', 'evaluations'].includes(mod.id) ? () => import('../views/MilestoneResultsView.vue')
    : ['milestones', 'progress'].includes(mod.id)
    ? () => import('../views/ProjectProgressV07View.vue')
    : mod.id === 'users' ? () => import('../views/UsersView.vue')
    : mod.id === 'lecturers' ? () => import('../views/LecturerDirectoryView.vue')
    : mod.id === 'proposals' ? () => import('../views/ProposalArchiveView.vue')
    : ['topics', 'topicregistrations', 'periods'].includes(mod.id) ? () => import('../views/TopicsManagementView.vue')
    : ['capacity', 'lecturerrequests', 'projects'].includes(mod.id) ? () => import('../views/LecturerSupervisionView.vue')
    : mod.id === 'lecturerconfirmation' ? () => import('../views/LecturerConfirmationView.vue')
    : () => import('../views/ModuleView.vue'),
  props: { moduleId: mod.id },
  meta: { title: mod.title, allowedRoles: mod.roles },
}))
const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/login', component: () => import('../views/LoginView.vue'), meta: { title: 'Đăng nhập' } },
    { path: '/', component: AppLayout, children: [{ path: '', redirect: '/dashboard' },
      { path: 'profile', component: () => import('../views/OwnProfileView.vue'),
        meta: { title: 'Hồ sơ của tôi', allowedRoles: ['Student', 'Lecturer'] } },
       ...moduleRoutes] },
    { path: '/:pathMatch(.*)*', component: () => import('../views/NotFoundView.vue') },
  ],
})
router.beforeEach(async (to) => {
  const auth = useAuthStore()
  await auth.initialize()
  if (to.path === '/login') return auth.isAuthenticated ? '/dashboard' : true
  if (!auth.isAuthenticated) return { path: '/login', query: { next: to.fullPath } }
  const roles = to.meta.allowedRoles as string[] | undefined
  if (roles && (!auth.role || !roles.includes(auth.role))) return '/dashboard'
  return true
})
export default router
