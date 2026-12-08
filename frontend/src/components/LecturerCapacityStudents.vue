<script setup lang="ts">
import { computed, onActivated, onMounted, onUnmounted, ref, watch } from 'vue'
import { useAuthStore } from '../stores/auth'
import { capacityStudentsApi, type CapacityStudent } from '../features/capacity/capacityStudents.api'
import { matchesListSearch } from '../utils/listSearch'
import { lecturerInitials } from '../features/capacity/capacityPresentation'

const auth = useAuthStore()
const rows = ref<CapacityStudent[]>([]), query = ref(''), loading = ref(false), loaded = ref(false), error = ref('')
const statusLabel = (status: string) => ({ DRAFT: 'Bản nháp', REGISTERED: 'Đã đăng ký', IN_PROGRESS: 'Đang thực hiện' }[status] ?? status)
const filtered = computed(() => rows.value.filter(row => matchesListSearch({
  studentName: row.studentName, studentCode: row.studentCode, topicTitle: row.topicTitle,
  periodName: row.periodName, status: statusLabel(row.status),
}, query.value)))
let controller: AbortController | undefined, sequence = 0, disposed = false
async function load() {
  const actor = auth.currentUser?.userId
  if (disposed || auth.role !== 'Lecturer' || !actor) return
  controller?.abort()
  const request = new AbortController(), version = ++sequence
  controller = request; loading.value = true; error.value = ''
  try {
    const result = await capacityStudentsApi.list(actor, request.signal)
    if (disposed || request.signal.aborted || version !== sequence || actor !== auth.currentUser?.userId) return
    rows.value = result; loaded.value = true
  } catch {
    if (disposed || request.signal.aborted || version !== sequence) return
    rows.value = []; loaded.value = false
    error.value = 'Chưa tải được danh sách sinh viên đang hướng dẫn. Vui lòng thử lại.'
  } finally {
    if (!disposed && version === sequence) loading.value = false
  }
}
watch(() => auth.currentUser?.userId, () => {
  controller?.abort(); sequence++; rows.value = []; loaded.value = false; query.value = ''; error.value = ''; loading.value = false
  void load()
})
onMounted(load)
onActivated(() => { if ((loaded.value || error.value) && !loading.value) void load() })
onUnmounted(() => { disposed = true; sequence++; controller?.abort() })
</script>

<template>
  <section class="capacity-students" aria-labelledby="capacity-students-title" :aria-busy="loading">
    <header class="students-heading">
      <div><h3 id="capacity-students-title">Sinh viên đang hướng dẫn <span v-if="loaded">({{ rows.length }})</span></h3>
        <p>Các đồ án đang hoạt động được tính vào số Đã nhận, trên tất cả các đợt đăng ký.</p></div>
      <button type="button" :disabled="loading" @click="load">{{ loading ? 'Đang tải…' : 'Làm mới danh sách sinh viên' }}</button>
    </header>
    <div v-if="error" class="students-error" role="alert">{{ error }}</div>
    <p v-else-if="loading" class="students-message" role="status">Đang tải danh sách sinh viên…</p>
    <template v-else-if="loaded">
      <div class="students-search"><label for="capacity-students-search">Tìm sinh viên đang hướng dẫn</label>
        <div><input id="capacity-students-search" v-model="query" type="search" placeholder="Họ tên, mã sinh viên, đồ án hoặc đợt đăng ký…">
          <button v-if="query" type="button" @click="query = ''">Xóa tìm kiếm</button></div>
      </div>
      <p class="students-count" role="status">Hiển thị {{ filtered.length }} / {{ rows.length }} sinh viên</p>
      <p v-if="!rows.length" class="students-message">Bạn chưa có sinh viên đang hướng dẫn.</p>
      <p v-else-if="!filtered.length" class="students-message">Không tìm thấy sinh viên phù hợp. Hãy thử từ khóa khác.</p>
      <div v-else class="students-scroll" tabindex="0" role="region" aria-label="Danh sách sinh viên đang hướng dẫn">
        <table><thead><tr><th scope="col">Sinh viên</th><th scope="col">Mã sinh viên</th><th scope="col">Đồ án</th><th scope="col">Đợt đăng ký</th><th scope="col">Trạng thái</th><th scope="col">Thao tác</th></tr></thead>
          <tbody><tr v-for="row in filtered" :key="row.projectId">
            <td><div class="student-identity"><span class="student-avatar" aria-hidden="true">{{ lecturerInitials(row.studentName || 'SV') }}</span><strong>{{ row.studentName || 'Chưa cập nhật' }}</strong></div></td>
            <td>{{ row.studentCode || 'Chưa cập nhật' }}</td><td class="student-project">{{ row.topicTitle || 'Chưa cập nhật tên đồ án' }}</td><td>{{ row.periodName || 'Chưa cập nhật' }}</td>
            <td><span class="student-status" :class="{ active: row.status === 'IN_PROGRESS' }">{{ statusLabel(row.status) }}</span></td>
            <td><RouterLink :to="{ path: '/project-hub', query: { tab: 'progress', projectId: row.projectId } }" :aria-label="`Xem đồ án của ${row.studentName || 'sinh viên'}`">Xem đồ án →</RouterLink></td>
          </tr></tbody>
        </table>
      </div>
    </template>
  </section>
</template>

<style scoped>
.capacity-students { min-width:0; border:1px solid #e1e9f5; border-radius:15px; background:#fff; padding:26px; }
.students-heading { display:flex; align-items:start; justify-content:space-between; gap:18px; flex-wrap:wrap; }.students-heading h3 { margin:0; font-size:18px; color:#30496b; line-height:1.5; }.students-heading h3 span { color:#6e83a1; font-size:15px; }.students-heading p { margin:7px 0 0; color:#6d819d; font-size:12px; line-height:1.7; }
button { min-height:40px; padding:9px 13px; border:1px solid #cfddf2; border-radius:8px; background:#fff; color:#5278b8; font:inherit; font-size:12px; font-weight:600; cursor:pointer; }button:hover:not(:disabled) { background:#f4f7ff; }button:disabled { opacity:.5; cursor:wait; }
.students-search { margin-top:22px; }.students-search label { display:block; margin-bottom:9px; font-size:12px; font-weight:600; color:#617897; }.students-search>div { display:flex; gap:10px; }.students-search input { flex:1; width:100%; min-width:0; min-height:44px; border:1px solid #d6e1f0; border-radius:9px; padding:11px 13px; color:#395578; background:#fff; font:inherit; font-size:13px; }.students-search button { flex:none; }
.students-count { margin:13px 0 18px; font-size:12px; color:#6d819d; }.students-message { color:#6d819d; font-size:13px; line-height:1.7; margin:20px 0 0; }.students-error { margin-top:20px; border:1px solid #efd0d9; border-radius:8px; padding:12px; background:#fff5f7; color:#a46d7b; font-size:13px; line-height:1.7; }
.students-scroll { min-width:0; max-width:100%; overflow:auto; }table { width:100%; min-width:850px; border-collapse:collapse; font-size:13px; text-align:left; }th { padding:14px 12px; background:#f4f7fd; color:#7186a4; font-size:11px; font-weight:600; }td { padding:18px 12px; border-bottom:1px solid #e8eef7; color:#526b8c; line-height:1.6; }td.student-project { width:25%; min-width:180px; overflow-wrap:anywhere; }.student-identity { display:flex; align-items:center; gap:11px; min-width:155px; }.student-identity strong { color:#344f73; }.student-avatar { width:36px; height:36px; flex:none; border-radius:50%; background:#edf3ff; color:#4776d7; display:grid; place-items:center; font-size:11px; font-weight:700; }.student-status { display:inline-block; border-radius:7px; padding:5px 9px; background:#eff4fd; color:#6382b4; font-size:11px; white-space:nowrap; }.student-status.active { background:#edf8f2; color:#568e76; }a { color:#356bd4; text-decoration:none; white-space:nowrap; font-weight:600; font-size:12px; }a:hover { text-decoration:underline; }
button:focus-visible,input:focus-visible,a:focus-visible,.students-scroll:focus-visible { outline:3px solid #adc7f7; outline-offset:3px; }
@media(max-width:600px) { .capacity-students { padding:22px 19px; }.students-heading h3 { font-size:17px; }.students-search>div { flex-wrap:wrap; }.students-search input { flex-basis:100%; font-size:16px; } }
</style>
