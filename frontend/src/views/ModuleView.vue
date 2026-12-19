<script setup lang="ts">
import ListSearch from '../components/ListSearch.vue'
import { useListSearch } from '../composables/useListSearch'
import { computed, ref, watch } from 'vue'
import { HttpError, request } from '../api/client'
import { moduleById, type ModuleId } from '../app/modules'

const props = defineProps<{ moduleId: ModuleId }>()
const item = computed(() => moduleById(props.moduleId))
const loading = ref(false)
const error = ref('')
const responseData = ref<unknown>(null)

const endpointByModule: Partial<Record<ModuleId, string>> = {
  dashboard: '/dashboard',
  milestones: '/milestones',
  progress: '/progress',
  submissions: '/submissions',
  evaluations: '/evaluations',
  ai: '/ai-analysis',
  notifications: '/notifications',
  statistics: '/statistics',
  reports: '/reports',
  automation: '/automation/runs',
  audit: '/audit-log',
  errors: '/system-errors',
  settings: '/settings',
}

async function load() {
  const endpoint = endpointByModule[props.moduleId]
  responseData.value = null
  error.value = ''
  if (!endpoint) return
  loading.value = true
  try {
    responseData.value = await request<unknown>(endpoint)
  } catch (cause) {
    error.value = cause instanceof HttpError
      ? cause.payload?.message ?? `API trả về lỗi ${cause.status}.`
      : cause instanceof Error ? cause.message : 'Không thể tải dữ liệu.'
  } finally {
    loading.value = false
  }
}

watch(() => props.moduleId, () => { void load() }, { immediate: true })

const rows = computed<Record<string, unknown>[]>(() => {
  const value = responseData.value
  if (Array.isArray(value)) return value.filter((x): x is Record<string, unknown> => !!x && typeof x === 'object')
  if (!value || typeof value !== 'object') return []
  const record = value as Record<string, unknown>
  for (const key of ['items', 'Items', 'rows', 'Rows']) {
    if (Array.isArray(record[key])) return (record[key] as unknown[])
      .filter((x): x is Record<string, unknown> => !!x && typeof x === 'object')
  }
  return Object.entries(record).map(([label, content]) => ({ label, value: content }))
})
const columns = computed(() => Object.keys(rows.value[0] ?? {}))
function display(value: unknown): string {
  if (value == null) return '—'
  if (typeof value === 'object') return JSON.stringify(value)
  return String(value)
}

const { listQuery, canSearch, filterList } = useListSearch(false)
</script>

<template>
  <section class="intro">
    <span class="section-chip">{{ item.group }} · {{ item.requirements }}</span>
    <h2>{{ item.title }}</h2>
    <p>{{ item.description }}</p>
  </section>
  <div class="detail-grid">
    <article class="panel">
      <div class="panel-heading"><div><h3>Dữ liệu</h3><p>Thông tin tải từ API theo quyền tài khoản hiện tại.</p></div>
        <button type="button" class="muted-button" :disabled="loading" @click="load">{{ loading ? 'Đang tải…' : 'Tải lại' }}</button>
      </div>
      <ListSearch v-if="canSearch" v-model="listQuery" :items="rows" label="Tìm kiếm dữ liệu" /><p v-if="error" class="module-error" role="alert">{{ error }}</p>
      <p v-else-if="loading" class="empty-cell">Đang tải dữ liệu…</p>
      <div v-else-if="rows.length" class="table-scroller">
        <table><thead><tr><th v-for="column in columns" :key="column">{{ column }}</th></tr></thead>
          <tbody><tr v-for="(row, index) in filterList(rows)" :key="String(row.id ?? index)">
            <td v-for="column in columns" :key="column">{{ display(row[column]) }}</td>
          </tr></tbody>
        </table>
      </div>
      <div v-else class="empty-cell"><strong>Chưa có dữ liệu</strong><p>API đã phản hồi thành công nhưng chưa có bản ghi.</p></div>
    </article>
    <aside class="panel info-panel"><h3>Phạm vi của module</h3><div class="info-label">Use Case</div>
      <div class="tag-list"><span v-for="uc in item.useCases" :key="uc" class="tag">{{ uc }}</span></div>
      <div class="info-label">API</div><code v-for="endpoint in item.endpoints" :key="endpoint" class="endpoint">{{ endpoint }}</code>
      <p class="disclaimer">Các thao tác ghi chỉ được cung cấp qua API có phân quyền; màn danh sách này chỉ đọc dữ liệu.</p>
    </aside>
  </div>
</template>

<style scoped>
.module-error { padding: 12px; border-radius: 8px; color: #9d2525; background: #fff2f2; }
td { overflow-wrap: anywhere; }
</style>
