import { computed, inject, onMounted, onUnmounted, provide, ref, shallowRef, watch, type InjectionKey } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useAuthStore } from '../../stores/auth'
import { projectProgressApi, type ProjectV07 } from '../progress/projectProgress.api'
import { githubApi } from '../github/github.api'
import type { GithubRepositoryLink } from '../github/github.types'
import { gitProgressApi, type GitProgressRun, type GitProgressRunListItem } from '../gitProgress/gitProgress.api'

export type IntegrationTab = 'repositories' | 'analysis' | 'weekly' | 'history'
export const integrationTabs: { id: IntegrationTab; label: string }[] = [
  { id: 'repositories', label: 'Repository GitHub' },
  { id: 'analysis', label: 'Phân tích AI' },
  { id: 'weekly', label: 'Báo cáo tuần' },
  { id: 'history', label: 'Lịch sử' },
]
const key: InjectionKey<ReturnType<typeof createIntegrationContext>> = Symbol('integration-hub')

export function createIntegrationContext() {
  const route = useRoute(), router = useRouter()
  const auth = useAuthStore()
  const canReadAnalysis = computed(() => auth.role === 'Lecturer' || auth.role === 'Admin')
  const projects = ref<ProjectV07[]>([]), projectId = ref('')
  const repositories = ref<GithubRepositoryLink[]>([]), repositoryId = ref('')
  const reports = ref<GitProgressRunListItem[]>([]), reportId = ref('')
  const report = shallowRef<GitProgressRun | null>(null)
  const loading = ref(false), repositoriesLoading = ref(false), reportsLoading = ref(false), reportLoading = ref(false)
  const writeBusy = ref(false), error = ref('')
  let disposed = false, repositorySequence = 0
  let reportsRequest: AbortController | undefined, detailRequest: AbortController | undefined
  const query = (name: string) => typeof route.query[name] === 'string' ? route.query[name] as string : ''
  const failure = (e: unknown) => e instanceof Error ? e.message : 'Không tải được dữ liệu đồ án.'
  const project = computed(() => projects.value.find(p => p.id === projectId.value))

  async function reloadRepositories() {
    const sequence = ++repositorySequence, id = projectId.value
    error.value = ''; repositoriesLoading.value = !!id
    if (!id) { repositories.value = []; repositoryId.value = ''; return }
    try {
      const rows = await githubApi.list(id)
      if (disposed || sequence !== repositorySequence || id !== projectId.value) return
      repositories.value = rows
      repositoryId.value = rows.find(r => r.id === repositoryId.value)?.id ??
        rows.find(r => r.id === query('repositoryId'))?.id ?? rows[0]?.id ?? ''
    } catch (e) { if (!disposed && sequence === repositorySequence) error.value = failure(e) }
    finally { if (!disposed && sequence === repositorySequence) repositoriesLoading.value = false }
  }
  async function reloadReport() {
    detailRequest?.abort(); report.value = null; reportLoading.value = false
    if (!canReadAnalysis.value || !reportId.value) return
    const request = new AbortController(), id = reportId.value, repository = repositoryId.value
    detailRequest = request; reportLoading.value = true
    try {
      const item = await gitProgressApi.get(id, request.signal)
      if (disposed || request.signal.aborted || reportId.value !== id || repositoryId.value !== repository) return
      if (item.repositoryLinkId !== repository || item.projectId !== projectId.value || item.status !== 'COMPLETED')
        throw new Error('Báo cáo Git không thuộc đồ án và repository đang chọn hoặc chưa hoàn tất.')
      report.value = item
    } catch (e) { if (!disposed && !request.signal.aborted) error.value = failure(e) }
    finally { if (!disposed && detailRequest === request) reportLoading.value = false }
  }
  async function reloadReports() {
    reportsRequest?.abort(); detailRequest?.abort()
    const id = repositoryId.value, previous = reportId.value
    reports.value = []; reportId.value = ''; report.value = null; reportsLoading.value = !!id
    if (!id) return
    const request = new AbortController(); reportsRequest = request
    try {
      const rows = await gitProgressApi.list(id, request.signal)
      if (disposed || request.signal.aborted || repositoryId.value !== id) return
      reports.value = rows.filter(r => r.status === 'COMPLETED')
      reportId.value = reports.value.find(r => r.id === previous)?.id ??
        reports.value.find(r => r.id === query('runId'))?.id ?? reports.value[0]?.id ?? ''
    } catch (e) { if (!disposed && !request.signal.aborted) error.value = failure(e) }
    finally { if (!disposed && reportsRequest === request) reportsLoading.value = false }
  }
  async function loadProjects() {
    loading.value = true
    try {
      const rows = await projectProgressApi.projects()
      if (disposed) return
      projects.value = rows
      projectId.value = rows.find(p => p.id === query('projectId'))?.id ?? rows[0]?.id ?? ''
    } catch (e) { if (!disposed) error.value = failure(e) }
    finally { if (!disposed) loading.value = false }
  }
  watch(projectId, () => {
    repositories.value = []; repositoryId.value = ''; reportId.value = ''; report.value = null
    void reloadRepositories()
  })
  watch(repositoryId, () => { void reloadReports() })
  watch([reportId, canReadAnalysis], () => { void reloadReport() })
  watch(() => route.query, () => {
    const requestedProject = query('projectId'), requestedRepository = query('repositoryId'), requestedReport = query('runId')
    if (requestedProject && requestedProject !== projectId.value && projects.value.some(p => p.id === requestedProject)) {
      projectId.value = requestedProject; return
    }
    if (requestedRepository && requestedRepository !== repositoryId.value && repositories.value.some(r => r.id === requestedRepository)) {
      repositoryId.value = requestedRepository; return
    }
    if (requestedReport && requestedReport !== reportId.value && reports.value.some(r => r.id === requestedReport)) reportId.value = requestedReport
  })
  // Persist only IDs validated against the accessible lists. Tab switches and
  // legacy deep links keep the same project, repository and completed report.
  watch([projectId, repositoryId, reportId, loading, repositoriesLoading, reportsLoading, reportLoading], () => {
    if (disposed || route.path !== '/ai-analysis' || loading.value || repositoriesLoading.value || reportsLoading.value || reportLoading.value) return
    const next = { ...route.query }
    for (const [name, value] of [['projectId', projectId.value], ['repositoryId', repositoryId.value], ['runId', reportId.value]]) {
      if (value) next[name] = value
      else delete next[name]
    }
    if (JSON.stringify(next) !== JSON.stringify(route.query)) void router.replace({ path: route.path, query: next })
  }, { flush: 'post' })
  onMounted(loadProjects)
  onUnmounted(() => { disposed = true; repositorySequence++; reportsRequest?.abort(); detailRequest?.abort() })
  return { projects, projectId, project, repositories, repositoryId, reports, reportId, report, loading,
    repositoriesLoading, reportsLoading, reportLoading, error, writeBusy, reloadRepositories, reloadReports }
}

export function provideIntegrationContext() {
  const context = createIntegrationContext(); provide(key, context); return context
}
export function optionalIntegrationContext() { return inject(key, null) }
export function useIntegrationContext() { return optionalIntegrationContext() ?? createIntegrationContext() }
