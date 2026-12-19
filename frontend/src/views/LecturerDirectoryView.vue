<script setup lang="ts">
import { computed, onMounted, onActivated, onUnmounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { useAuthStore } from '../stores/auth'
import { lecturersApi } from '../features/lecturers/lecturers.api'
import { globalCapacityApi } from '../features/capacity/globalCapacity.api'
import { capacityLabel, capacityPercent, capacityState, lecturerInitials, type CapacityState } from '../features/capacity/capacityPresentation'
import type { LecturerDirectoryEntry } from '../features/lecturers/lecturers.types'
import type { LecturerCapacityV06 } from '../features/supervision/supervision.api'
import { matchesListSearch } from '../utils/listSearch'
import { HttpError } from '../api/client'
const props=defineProps<{embedded?:boolean; manageCapacities?:boolean}>()
const auth=useAuthStore(), router=useRouter()
const isStudent=computed(()=>auth.role==='Student')
const canManage=computed(()=>props.manageCapacities && auth.role==='Admin')
const items=ref<LecturerDirectoryEntry[]>([]), capacities=ref<LecturerCapacityV06[]>([])
const query=ref(''), stateFilter=ref<CapacityState|'all'>('all'), loading=ref(true)
const error=ref(''), capacityError=ref(''), mutationError=ref(''), success=ref(''), savingId=ref('')
const drafts=ref<Record<string,number|string>>({})
const byLecturer=computed(()=>new Map(capacities.value.map(c=>[c.lecturerUserId,c])))
const rows=computed(()=>items.value.map(item=>({...item,capacity:byLecturer.value.get(item.id)})))
const filtered=computed(()=>rows.value.filter(row=>(stateFilter.value==='all'||capacityState(row.capacity)===stateFilter.value) &&
  matchesListSearch({fullName:row.fullName,specialty:row.specialty,capacity:row.capacity,label:capacityLabel(row.capacity)},query.value)))
const columns=computed(()=>4+(isStudent.value||canManage.value?1:0))
let sequence=0, disposed=false, initialized=false
function validDraft(row: LecturerCapacityV06) {
  const value=drafts.value[row.lecturerUserId]
  return typeof value==='number' && Number.isInteger(value) && value>=row.currentStudents && value<=1000 && value>=0
}
function changed(row: LecturerCapacityV06) { return drafts.value[row.lecturerUserId]!==row.maxStudents }
async function load() {
  if(savingId.value)return
  const current=++sequence, actor=auth.currentUser?.userId
  loading.value=true;error.value='';capacityError.value=''
  const [directory,capacity]=await Promise.allSettled([lecturersApi.list(),globalCapacityApi.list()])
  if(disposed||current!==sequence||auth.currentUser?.userId!==actor)return
  if(directory.status==='fulfilled')items.value=directory.value
  else {items.value=[];error.value='Chưa tải được danh sách giảng viên. Vui lòng thử lại.'}
  if(capacity.status==='fulfilled'){
    const previous=byLecturer.value,oldDrafts=drafts.value
    capacities.value=capacity.value
    drafts.value=Object.fromEntries(capacity.value.map(row=>[row.lecturerUserId,
      previous.has(row.lecturerUserId)&&oldDrafts[row.lecturerUserId]!==undefined&&oldDrafts[row.lecturerUserId]!==previous.get(row.lecturerUserId)?.maxStudents
        ?oldDrafts[row.lecturerUserId]:row.maxStudents]))
  } else {capacities.value=[];drafts.value={};capacityError.value='Chưa tải được sức chứa. Không thể xác định số suất còn trống; hãy làm mới để thử lại.'}
  loading.value=false;initialized=true
}
async function save(row: LecturerCapacityV06) {
  if(!canManage.value||savingId.value||loading.value||!validDraft(row)||!changed(row))return
  const actor=auth.currentUser?.userId,amount=drafts.value[row.lecturerUserId] as number
  let refreshAfterConflict=false
  mutationError.value='';success.value='';savingId.value=row.lecturerUserId
  try {
    const saved=await globalCapacityApi.update(row.lecturerUserId,amount)
    if(disposed||actor!==auth.currentUser?.userId)return
    capacities.value=capacities.value.map(item=>item.lecturerUserId===row.lecturerUserId?{...item,...saved}:item)
    drafts.value[row.lecturerUserId]=saved.maxStudents
    success.value=`Đã lưu giới hạn hướng dẫn của ${row.lecturerName}.`
  } catch(e) {
    if(!disposed&&actor===auth.currentUser?.userId){
      mutationError.value=e instanceof HttpError&&e.payload?.message?e.payload.message:'Chưa lưu được sức chứa. Vui lòng thử lại.'
      refreshAfterConflict=e instanceof HttpError&&e.payload?.code==='CAPACITY_BELOW_CURRENT'
    }
  } finally {if(!disposed&&actor===auth.currentUser?.userId)savingId.value=''}
  if(refreshAfterConflict&&!disposed&&actor===auth.currentUser?.userId)await load()
}
function register(row?:LecturerCapacityV06) {
  if(!isStudent.value||!row||capacityState(row)!=='available'||loading.value)return
  void router.push({path:'/lecturer-requests',query:{lecturerId:row.lecturerUserId}})
}
watch(()=>auth.currentUser?.userId,()=>{
  sequence++;items.value=[];capacities.value=[];drafts.value={};savingId.value='';success.value='';mutationError.value='';query.value='';stateFilter.value='all'
  if(auth.currentUser)void load()
})
onMounted(()=>{void load()})
onActivated(()=>{if(initialized&&!loading.value&&!savingId.value)void load()})
onUnmounted(()=>{disposed=true;sequence++})
</script>
<template>
  <section class="lecturer-directory" :aria-busy="loading||!!savingId" aria-label="Danh sách giảng viên">
    <header v-if="!embedded" class="directory-heading"><h2>Danh sách giảng viên</h2><p>Tra cứu giảng viên, chuyên môn và số suất hướng dẫn.</p></header>
    <article class="directory-card">
      <div v-if="manageCapacities" class="management-heading"><h3>Quản lý sức chứa giảng viên</h3><p>Điều chỉnh giới hạn hướng dẫn chung cho từng giảng viên.</p></div>
      <div class="directory-toolbar">
        <div class="directory-search"><label for="directory-query">Tìm kiếm giảng viên</label><div><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="10.5" cy="10.5" r="7" /><path d="m16 16 5 5" /></svg><input id="directory-query" v-model="query" type="search" maxlength="200" placeholder="Tìm họ tên hoặc chuyên môn…"></div></div>
        <div class="directory-filter"><label for="directory-state">Trạng thái sức chứa</label><select id="directory-state" v-model="stateFilter"><option value="all">Tất cả trạng thái</option><option value="available">Còn suất hướng dẫn</option><option value="full">Đã đủ chỉ tiêu</option><option value="paused">Không nhận hướng dẫn</option><option value="over">Vượt giới hạn</option><option value="unknown">Chưa có dữ liệu</option></select></div>
        <button type="button" class="directory-refresh" :disabled="loading||!!savingId" @click="load"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M20 8a8 8 0 1 0 1 7M20 3v6h-6" /></svg>{{loading?'Đang tải…':'Làm mới'}}</button>
      </div>
      <p v-if="!loading&&!error" class="directory-count">Hiển thị {{filtered.length}}{{filtered.length!==items.length?' / '+items.length:''}} giảng viên<span v-if="query||stateFilter!=='all'"> theo bộ lọc</span><button v-if="query||stateFilter!=='all'" type="button" @click="query='';stateFilter='all'">Xóa bộ lọc</button></p>
      <p v-if="error" class="directory-alert" role="alert">{{error}}</p><p v-if="capacityError" class="directory-alert" role="alert">{{capacityError}}</p>
      <p v-if="success" class="directory-success" role="status">{{success}}</p><p v-if="mutationError" class="directory-alert" role="alert">{{mutationError}}</p>
      <div class="directory-table-scroll" tabindex="0" aria-label="Bảng giảng viên, cuộn ngang khi cần"><table class="directory-table"><thead><tr><th scope="col">Giảng viên</th><th scope="col">Chuyên môn</th><th scope="col">Sức chứa</th><th scope="col">Trạng thái</th><th v-if="isStudent" scope="col">Thao tác</th><th v-if="canManage" scope="col">Chỉnh giới hạn</th></tr></thead><tbody>
        <tr v-if="loading"><td :colspan="columns" class="directory-empty" role="status">Đang tải danh sách giảng viên…</td></tr>
        <tr v-else-if="error"><td :colspan="columns" class="directory-empty">Danh sách chưa sẵn sàng. Bấm Làm mới để thử lại.</td></tr>
        <tr v-else-if="!filtered.length"><td :colspan="columns" class="directory-empty">{{items.length?'Không có giảng viên phù hợp với bộ lọc.':'Chưa có giảng viên đang hoạt động.'}}</td></tr>
        <template v-else><tr v-for="lecturer in filtered" :key="lecturer.id">
          <td><div class="lecturer-person"><span class="lecturer-avatar" aria-hidden="true">{{lecturerInitials(lecturer.fullName)}}</span><strong>{{lecturer.fullName}}</strong></div></td>
          <td><span class="lecturer-specialty" :class="{'is-empty':!lecturer.specialty}">{{lecturer.specialty||'Chưa cập nhật'}}</span></td>
          <td><template v-if="lecturer.capacity"><span class="capacity-numbers"><strong>{{lecturer.capacity.currentStudents}} / {{lecturer.capacity.maxStudents}}</strong> sinh viên</span><div class="capacity-track" :class="capacityState(lecturer.capacity)" role="progressbar" :aria-label="`Mức sử dụng sức chứa của ${lecturer.fullName}`" :aria-valuenow="capacityPercent(lecturer.capacity)" aria-valuemin="0" aria-valuemax="100" :aria-valuetext="`${lecturer.capacity.currentStudents} trên ${lecturer.capacity.maxStudents} sinh viên`"><span :style="{width:capacityPercent(lecturer.capacity)+'%'}"></span></div></template><span v-else class="capacity-unknown">Chưa có dữ liệu</span></td>
          <td><span class="capacity-badge" :class="capacityState(lecturer.capacity)"><span class="badge-dot" aria-hidden="true"></span>{{capacityLabel(lecturer.capacity)}}</span></td>
          <td v-if="isStudent"><button type="button" class="register-button" :disabled="!lecturer.capacity||capacityState(lecturer.capacity)!=='available'" @click="register(lecturer.capacity)">Đăng ký hướng dẫn</button></td>
          <td v-if="canManage"><form v-if="lecturer.capacity" class="admin-capacity-form" @submit.prevent="save(lecturer.capacity)"><input v-model.number="drafts[lecturer.id]" type="number" :min="lecturer.capacity.currentStudents" max="1000" step="1" required :aria-label="`Giới hạn hướng dẫn của ${lecturer.fullName}`" :disabled="!!savingId"><button type="submit" :disabled="!!savingId||!validDraft(lecturer.capacity)||!changed(lecturer.capacity)">{{savingId===lecturer.id?'Đang lưu…':'Lưu'}}</button></form><span v-else class="capacity-unknown">Chưa thể chỉnh sửa</span></td>
        </tr></template>
      </tbody></table></div>
      <p class="directory-footnote"><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9" /><path d="M12 11v6M12 7h.01" /></svg>Sức chứa được tính trên tất cả các đợt.</p>
    </article>
  </section>
</template>
<style scoped>
.lecturer-directory { min-width:0; color:#344867; }
.directory-heading { margin-bottom:24px; }.directory-heading h2 { font-size:26px; color:#233b5b; margin:0 0 10px; }.directory-heading p { color:#8290a7; font-size:14px; line-height:1.6; margin:0; }
.directory-card { background:#fff; border:1px solid #e2e9f3; border-radius:16px; padding:24px; min-width:0; box-shadow:0 3px 14px #375c9003; }
.directory-toolbar { display:grid; grid-template-columns:minmax(200px,1fr) 220px auto; gap:16px; align-items:end; }
.directory-toolbar label { display:block; font-size:12px; font-weight:650; color:#607490; margin:0 0 9px; }
.directory-search>div { position:relative; }.directory-search svg { position:absolute; width:20px; height:20px; left:13px; top:13px; color:#8c9db6; pointer-events:none; }
.directory-toolbar input,.directory-toolbar select { width:100%; min-width:0; height:46px; padding:11px 13px; border:1px solid #d7e1ef; background:#fff; color:#445b7a; border-radius:9px; font-size:13px; }
.directory-toolbar input { padding-left:42px; }.directory-toolbar input::placeholder { color:#94a2b7; }
.directory-toolbar input:focus,.directory-toolbar select:focus,.admin-capacity-form input:focus { outline:3px solid #e2ecff; border-color:#8baded; }
.directory-refresh { display:flex; align-items:center; justify-content:center; gap:8px; height:46px; padding:10px 17px; border:1px solid #cad9f4; border-radius:9px; background:#fff; color:#3767be; cursor:pointer; font-size:13px; font-weight:600; white-space:nowrap; }
.directory-refresh svg { width:19px; height:19px; }.directory-refresh:hover:not(:disabled) { background:#f3f7ff; }
.directory-count { margin:19px 0 20px; display:flex; flex-wrap:wrap; align-items:center; gap:4px; color:#6a7e9b; font-size:12px; line-height:1.6; }.directory-count button { border:0; background:none; color:#396ac7; font-size:12px; cursor:pointer; padding:0 4px; text-decoration:underline; text-underline-offset:2px; }
.directory-table-scroll { min-width:0; overflow-x:auto; border-radius:9px; }
.directory-table { width:100%; min-width:640px; border-collapse:collapse; table-layout:auto; }
.directory-table th { background:#f3f6fc; color:#7a8da8; font-size:11px; font-weight:650; text-align:left; padding:14px 16px; border-bottom:1px solid #e9eef7; white-space:nowrap; }
.directory-table td { padding:21px 16px; border-bottom:1px solid #edf1f7; font-size:13px; color:#455c7d; vertical-align:middle; }
.directory-table tbody tr:last-child td { border-bottom:0; }.directory-table tbody tr:hover { background:#fcfdff; }
.lecturer-person { display:flex; align-items:center; gap:12px; min-width:140px; }.lecturer-person strong { font-size:13px; color:#2f4465; font-weight:650; max-width:220px; overflow-wrap:anywhere; }
.lecturer-avatar { display:grid; place-items:center; width:40px; height:40px; flex:none; border-radius:50%; background:#e8f0ff; color:#3563bd; font-size:13px; font-weight:700; }
.lecturer-specialty { display:inline-block; max-width:210px; background:#f0f3fb; color:#637ba5; border-radius:6px; padding:5px 11px; font-size:12px; line-height:1.5; overflow-wrap:anywhere; }.lecturer-specialty.is-empty { color:#9aa6b8; background:#f6f8fc; }
.capacity-numbers { display:block; color:#8998ad; font-size:11px; white-space:nowrap; }.capacity-numbers strong { font-size:13px; color:#435b7e; font-weight:600; }
.capacity-track { width:150px; max-width:100%; height:6px; background:#e8edf6; border-radius:7px; margin-top:9px; overflow:hidden; }.capacity-track>span { display:block; height:100%; border-radius:7px; background:#4076df; }.capacity-track.over>span { background:#ce7181; }
.capacity-badge { display:inline-flex; align-items:center; gap:6px; border-radius:7px; padding:6px 9px; background:#f0f3f8; color:#8796aa; white-space:nowrap; font-size:11px; line-height:1.4; font-weight:500; }.badge-dot { width:5px; height:5px; border-radius:50%; background:currentColor; }.capacity-badge.available { background:#edf8f2; color:#448e70; }.capacity-badge.full { color:#a58036; background:#fcf5e7; }.capacity-badge.over { color:#b86578; background:#fff0f3; }
.capacity-unknown { color:#94a2b6; font-size:12px; }.directory-empty { text-align:center; padding:40px!important; color:#91a0b4!important; }
.directory-footnote { display:flex; align-items:center; gap:9px; margin:17px 0 0; padding-top:16px; border-top:1px solid #eaf0f8; color:#687d9b; font-size:11px; line-height:1.5; }.directory-footnote svg { width:17px; height:17px; flex:none; }
.directory-alert,.directory-success { border:1px solid #eed2d9; background:#fff7f8; color:#a36576; padding:12px 14px; border-radius:8px; font-size:12px; line-height:1.7; margin:14px 0; }.directory-success { color:#4a806c; background:#f1faf6; border-color:#cee5da; }
.register-button,.admin-capacity-form button { min-height:36px; background:#3064cd; color:#fff; border:0; border-radius:8px; padding:9px 12px; font-size:11px; font-weight:600; white-space:nowrap; cursor:pointer; }
.admin-capacity-form { display:flex; align-items:center; gap:7px; }.admin-capacity-form input { width:78px; min-height:36px; border:1px solid #d5dfef; background:#fff; border-radius:7px; padding:7px 9px; font-size:12px; color:#476283; }
.directory-card button:disabled { opacity:.45; cursor:not-allowed; }.register-button:disabled { background:#b5c4df; color:#fff; }
.directory-card button:focus-visible,.directory-table-scroll:focus-visible { outline:3px solid #adc7f7; outline-offset:3px; }.lecturer-directory svg { fill:none; stroke:currentColor; stroke-width:1.7; stroke-linecap:round; stroke-linejoin:round; }
.management-heading { margin-bottom:24px; }.management-heading h3 { font-size:18px; color:#2e4668; margin:0 0 8px; }.management-heading p { font-size:13px; color:#8a99ad; margin:0; line-height:1.6; }
@media(max-width:1050px) { .directory-toolbar { grid-template-columns:minmax(170px,1fr) 190px; }.directory-refresh { grid-column:2; }.directory-search { grid-row:1/3; align-self:start; }.directory-filter { grid-column:2; } }
@media(max-width:600px) { .directory-card { padding:19px 16px; }.directory-toolbar { grid-template-columns:1fr; gap:13px; }.directory-search,.directory-filter,.directory-refresh { grid-column:auto; grid-row:auto; }.directory-count { margin:17px 0; }.directory-refresh { justify-self:start; height:40px; }.directory-table th { padding:13px 12px; }.directory-table td { padding:18px 12px; } }
</style>
