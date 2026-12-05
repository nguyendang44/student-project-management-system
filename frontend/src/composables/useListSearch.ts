import { computed, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { useAuthStore } from '../stores/auth'
import { matchesListSearch } from '../utils/listSearch'
export function useListSearch(adminOnly: boolean | (() => boolean) = false) {
  const auth = useAuthStore(), listQuery = ref('')
  const route = useRoute()
  watch(() => [route.query.projectId, route.query.requestId, route.query.entryId, route.query.revisionId], (next, prev) => {
    if (next.some((value, i) => value !== prev[i])) listQuery.value = ''
  })
  const canSearch = computed(() => !(typeof adminOnly === 'function' ? adminOnly() : adminOnly) || auth.role === 'Admin')
  const matches = (value: unknown) => matchesListSearch(value, canSearch.value ? listQuery.value : '')
  function filterList<T>(rows: readonly T[] | null | undefined): T[] { return (rows ?? []).filter(matches) }
  return { listQuery, canSearch, filterList, matches }
}
