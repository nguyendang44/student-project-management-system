import { computed, inject, onMounted, onUnmounted, provide, ref, watch, type InjectionKey } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { projectProgressApi, type ProjectV07 } from '../progress/projectProgress.api'
function createContext() {
  const route = useRoute(), router = useRouter()
  const projects = ref<ProjectV07[]>([]), projectId = ref(''), loading = ref(false), busy = ref(false), dirty = ref(false), error = ref('')
  let sequence = 0, disposed = false
  const project = computed(() => projects.value.find(p => p.id === projectId.value))
  async function refresh() {
    const version = ++sequence; loading.value = true; error.value = ''
    try {
      const rows = await projectProgressApi.projects()
      if (disposed || sequence !== version) return
      projects.value = rows
      const requested = typeof route.query.projectId === 'string' ? route.query.projectId : ''
      projectId.value = rows.find(p => p.id === requested)?.id ?? rows.find(p => p.id === projectId.value)?.id ?? rows[0]?.id ?? ''
    } catch (e) { if (!disposed && sequence === version) error.value = e instanceof Error ? e.message : 'Chưa tải được đồ án.' }
    finally { if (!disposed && sequence === version) loading.value = false }
  }
  watch(() => route.query.projectId, id => { if (typeof id === 'string' && projects.value.some(p => p.id === id)) projectId.value = id })
  watch([projectId, loading], () => {
    if (disposed || loading.value || route.path !== '/project-hub') return
    if (route.query.projectId !== (projectId.value || undefined))
      void router.replace({ path: route.path, query: { ...route.query, projectId: projectId.value || undefined, milestoneId: undefined }, hash: route.hash })
  }, { flush: 'post' })
  onMounted(refresh)
  onUnmounted(() => { disposed = true; sequence++ })
  return { projects, projectId, project, loading, busy, dirty, error, refresh }
}
const key: InjectionKey<ReturnType<typeof createContext>> = Symbol('project-hub')
export function provideProjectHub() { const context = createContext(); provide(key, context); return context }
export function optionalProjectHub() { return inject(key, null) }
