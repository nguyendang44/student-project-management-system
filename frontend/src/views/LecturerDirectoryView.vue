<script setup lang="ts">
import { computed, onMounted, onActivated, onUnmounted, ref } from 'vue'
import { lecturersApi } from '../features/lecturers/lecturers.api'
import { globalCapacityApi } from '../features/capacity/globalCapacity.api'
import type { LecturerDirectoryEntry } from '../features/lecturers/lecturers.types'
import type { LecturerCapacityV06 } from '../features/supervision/supervision.api'
import ListSearch from '../components/ListSearch.vue'
import { useListSearch } from '../composables/useListSearch'
const props = defineProps<{ embedded?: boolean }>()
const { listQuery, filterList } = useListSearch()
const items = ref<LecturerDirectoryEntry[]>([]), capacities = ref<LecturerCapacityV06[]>([])
const loading = ref(true), error = ref(''), capacityError = ref('')
const byLecturer = computed(() => new Map(capacities.value.map(c => [c.lecturerUserId, c])))
const searchableItems = computed(() => items.value.map(item => ({ ...item, capacity: byLecturer.value.get(item.id) })))
let sequence = 0, disposed = false
async function load() {
  const current = ++sequence
  loading.value = true; error.value = ''; capacityError.value = ''
  const [directory, capacity] = await Promise.allSettled([lecturersApi.list(), globalCapacityApi.list()])
  if (disposed || current !== sequence) return
  if (directory.status === 'fulfilled') items.value = directory.value
  else { items.value = []; error.value = 'Không tải được danh sách giảng viên. Hãy thử tải lại.' }
  if (capacity.status === 'fulfilled') capacities.value = capacity.value
  else { capacities.value = []; capacityError.value = 'Chưa tải được sức chứa. Danh sách vẫn hiển thị; hãy tải lại để cập nhật số suất.' }
  loading.value = false
}
onMounted(() => { if (!props.embedded) void load() })
onActivated(() => { if (props.embedded) void load() })
onUnmounted(() => { disposed = true; sequence++ })
</script>
<template>
  <section v-if="!embedded" class="intro"><span class="section-chip">Đề tài · FR-04</span><h2>Danh sách giảng viên</h2><p>Tra cứu giảng viên, chuyên môn và sức chứa hướng dẫn.</p></section>
  <p v-if="error" role="alert" class="user-alert error">{{ error }}</p>
  <p v-if="capacityError" role="alert" class="user-alert error">{{ capacityError }}</p>
  <article class="panel">
    <ListSearch v-model="listQuery" :items="searchableItems" label="Tìm kiếm giảng viên" placeholder="Họ tên, chuyên môn hoặc sức chứa…" />
    <button type="button" class="action-secondary" :disabled="loading" @click="load">Làm mới danh sách</button>
    <div class="table-scroller"><table class="lecturer-directory-spaced"><thead><tr><th>Họ tên</th><th>Chuyên môn</th><th>Sức chứa</th></tr></thead><tbody>
      <tr v-if="loading"><td colspan="3" class="empty-cell">Đang tải...</td></tr>
      <tr v-else-if="!items.length"><td colspan="3" class="empty-cell">Chưa có giảng viên đang hoạt động.</td></tr>
      <tr v-for="lecturer in loading ? [] : filterList(searchableItems)" :key="lecturer.id"><td>{{ lecturer.fullName }}</td><td>{{ lecturer.specialty || 'Chưa cập nhật' }}</td>
        <td v-if="lecturer.capacity"><strong>{{ lecturer.capacity.currentStudents }} / {{ lecturer.capacity.maxStudents }}</strong><small class="capacity-note">Đã nhận / Tối đa · {{ lecturer.capacity.remaining > 0 ? 'Còn ' + lecturer.capacity.remaining + ' suất' : 'Hết chỗ' }}</small></td>
        <td v-else>Chưa có dữ liệu sức chứa</td></tr>
    </tbody></table></div>
  </article>
</template>

<style scoped>
/* v0.6.9: lecturer directory only. Distinct, breathable cells without affecting other tables. */
.lecturer-directory-spaced {
  width: 100%;
  border-collapse: separate;
  border-spacing: 0 12px;
  table-layout: fixed;
}
.lecturer-directory-spaced th {
  padding: 14px 22px;
  background: #f4f7fc;
  color: #566783;
  border-bottom: 1px solid #e3e9f3;
}
.lecturer-directory-spaced th:first-child { width: 30%; }
.lecturer-directory-spaced tbody td {
  padding: 19px 22px;
  border-top: 1px solid #dce4f0;
  border-bottom: 1px solid #dce4f0;
  background: #fafdff;
  color: #344560;
  font-size: 14px;
  line-height: 1.6;
  vertical-align: middle;
  overflow-wrap: anywhere;
}
.lecturer-directory-spaced tbody td:first-child {
  border-left: 1px solid #dce4f0;
  border-radius: 10px 0 0 10px;
  font-weight: 650;
}
.lecturer-directory-spaced tbody td + td { border-left: 1px solid #e3e9f3; }
.lecturer-directory-spaced tbody td:last-child {
  border-right: 1px solid #dce4f0;
  border-radius: 0 10px 10px 0;
}
.lecturer-directory-spaced tbody td:only-child { border-radius: 10px; }
.lecturer-directory-spaced tbody tr:hover td { background: #f1f6ff; }
.capacity-note { display:block; color:#64748b; font-size:.8rem; }
@media (max-width: 600px) {
  .lecturer-directory-spaced th { padding: 12px 14px; }
  .lecturer-directory-spaced tbody td { padding: 15px 14px; }
}
</style>
