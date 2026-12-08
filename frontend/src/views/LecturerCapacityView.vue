<script setup lang="ts">
import { computed, onMounted, onActivated, onUnmounted, ref, watch } from 'vue'
import { useAuthStore } from '../stores/auth'
import { globalCapacityApi } from '../features/capacity/globalCapacity.api'
import { capacityLabel, capacityPercent, capacityState } from '../features/capacity/capacityPresentation'
import type { LecturerCapacityV06 } from '../features/supervision/supervision.api'
import { HttpError } from '../api/client'
import LecturerDirectoryView from './LecturerDirectoryView.vue'
import LecturerCapacityStudents from '../components/LecturerCapacityStudents.vue'
const auth=useAuthStore()
const own=ref<LecturerCapacityV06|null>(null), draft=ref<number|string>(0), loading=ref(true), saving=ref(false)
const loadError=ref(''), error=ref(''), success=ref('')
const dirty=computed(()=>!!own.value&&draft.value!==own.value.maxStudents)
const valid=computed(()=>!!own.value&&typeof draft.value==='number'&&Number.isInteger(draft.value)&&draft.value>=0&&draft.value>=own.value.currentStudents&&draft.value<=1000)
const validation=computed(()=>dirty.value&&!valid.value ? `Giới hạn phải là số nguyên từ ${own.value?.currentStudents??0} đến 1000.` : '')
let disposed=false, sequence=0, initialized=false
async function load() {
  if(auth.role!=='Lecturer'||saving.value)return
  const actor=auth.currentUser?.userId, version=++sequence, keepDraft=dirty.value
  loading.value=true;loadError.value=''
  try {
    const data=await globalCapacityApi.list()
    if(disposed||version!==sequence||actor!==auth.currentUser?.userId)return
    own.value=data.find(row=>row.lecturerUserId===actor)??null
    if(!own.value)loadError.value='Chưa tìm thấy thông tin sức chứa của bạn. Vui lòng liên hệ quản trị viên.'
    else if(!keepDraft)draft.value=own.value.maxStudents
  } catch(e) {if(!disposed&&version===sequence){own.value=null;loadError.value='Chưa tải được sức chứa. Vui lòng thử lại.'}}
  finally {if(!disposed&&version===sequence){loading.value=false;initialized=true}}
}
function reset() {if(own.value&&!saving.value){draft.value=own.value.maxStudents;error.value='';success.value=''}}
async function save() {
  if(auth.role!=='Lecturer'||!own.value||!valid.value||!dirty.value||saving.value||loading.value)return
  const actor=auth.currentUser?.userId, lecturerId=own.value.lecturerUserId, amount=draft.value as number
  let refreshAfterConflict=false
  if(actor!==lecturerId)return
  saving.value=true;error.value='';success.value=''
  try {
    const result=await globalCapacityApi.update(lecturerId,amount)
    if(disposed||actor!==auth.currentUser?.userId)return
    own.value={...own.value!,...result};draft.value=result.maxStudents;success.value='Đã lưu thay đổi sức chứa hướng dẫn.'
  } catch(e) {
    if(!disposed&&actor===auth.currentUser?.userId){
      error.value=e instanceof HttpError&&e.payload?.message?e.payload.message:'Chưa lưu được sức chứa. Vui lòng thử lại.'
      refreshAfterConflict=e instanceof HttpError&&e.payload?.code==='CAPACITY_BELOW_CURRENT'
    }
  } finally {if(!disposed&&actor===auth.currentUser?.userId)saving.value=false}
  if(refreshAfterConflict&&!disposed&&actor===auth.currentUser?.userId)await load()
}
watch(()=>auth.currentUser?.userId,()=>{sequence++;own.value=null;draft.value=0;error.value='';success.value='';saving.value=false;if(auth.role==='Lecturer')void load()})
onMounted(()=>{if(auth.role==='Lecturer')void load()})
onActivated(()=>{if(initialized&&!loading.value&&!saving.value)void load()})
onUnmounted(()=>{disposed=true;sequence++})
</script>
<template>
  <LecturerDirectoryView v-if="auth.role==='Admin'" embedded manage-capacities />
  <section v-else-if="auth.role==='Lecturer'" class="own-capacity" :aria-busy="loading||saving" aria-label="Sức chứa của tôi">
    <div v-if="loading" class="capacity-state" role="status">Đang tải sức chứa của bạn…</div>
    <div v-else-if="loadError" class="capacity-state"><p role="alert">{{loadError}}</p><button type="button" class="capacity-secondary" @click="load">Thử lại</button></div>
    <template v-else-if="own">
      <div class="capacity-stats">
        <article><span class="capacity-stat-icon students" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M9 3a4 4 0 1 0 0 8 4 4 0 0 0 0-8M17 4a4 4 0 0 1 0 7M22 21v-2a4 4 0 0 0-3-3.8" /></svg></span><div><h3>Đã nhận</h3><p><strong>{{own.currentStudents}}</strong> sinh viên</p></div></article>
        <article><span class="capacity-stat-icon maximum" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="m3 7 9-5 9 5-9 5-9-5ZM3 12l9 5 9-5M3 17l9 5 9-5" /></svg></span><div><h3>Giới hạn</h3><p><strong>{{own.maxStudents}}</strong> sinh viên</p></div></article>
        <article><span class="capacity-stat-icon remaining" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M6 11V4h12v7M4 11h16v5H4zM6 16v5m12-5v5" /></svg></span><div><h3>Còn trống</h3><p><strong>{{own.remaining}}</strong> suất</p></div></article>
      </div>
      <div class="capacity-columns">
        <article class="capacity-card"><h3>Điều chỉnh sức chứa</h3><form @submit.prevent="save">
          <label for="own-capacity-limit">Giới hạn sinh viên</label><input id="own-capacity-limit" v-model.number="draft" type="number" :min="own.currentStudents" max="1000" step="1" required :disabled="saving" aria-describedby="own-capacity-hint own-capacity-validation" :aria-invalid="!!validation||undefined" @input="error='';success=''">
          <p id="own-capacity-hint" class="capacity-hint">Không được thấp hơn {{own.currentStudents}} sinh viên đang hướng dẫn.</p><p id="own-capacity-validation" class="capacity-validation">{{validation}}</p>
          <p v-if="error" class="capacity-error" role="alert">{{error}}</p><p v-if="success" class="capacity-success" role="status">{{success}}</p>
          <div class="capacity-buttons"><button type="submit" class="capacity-primary" :disabled="saving||!dirty||!valid">{{saving?'Đang lưu…':'Lưu thay đổi'}}</button><button type="button" class="capacity-secondary" :disabled="saving||!dirty" @click="reset">Hủy thay đổi</button></div>
        </form></article>
        <article class="capacity-card usage-card"><div class="usage-heading"><h3>Mức sử dụng hiện tại</h3><button type="button" class="capacity-reload" :disabled="saving||loading" @click="load" aria-label="Làm mới sức chứa" title="Làm mới sức chứa"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M20 8a8 8 0 1 0 1 7M20 3v6h-6" /></svg></button></div>
          <div class="usage-track" :class="capacityState(own)" role="progressbar" aria-label="Mức sử dụng sức chứa đã lưu" :aria-valuenow="capacityPercent(own)" aria-valuemin="0" aria-valuemax="100" :aria-valuetext="`${own.currentStudents} trên ${own.maxStudents} sinh viên`"><span :style="{width:capacityPercent(own)+'%'}"></span></div>
          <div class="usage-caption"><p><strong>{{own.currentStudents}} / {{own.maxStudents}}</strong> sinh viên</p><span class="usage-badge" :class="capacityState(own)">{{capacityLabel(own)}}</span></div>
          <p v-if="dirty" class="capacity-draft-note">Bạn đang chỉnh sửa. Nhấn Lưu thay đổi để áp dụng giới hạn mới.</p>
          <div class="capacity-info"><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9" /><path d="M12 11v6M12 7h.01" /></svg><p>Áp dụng chung cho mọi đợt đăng ký. Giới hạn được kế thừa sang đợt mới.</p></div>
        </article>
      </div>
    </template>
    <LecturerCapacityStudents />
  </section>
</template>
<style scoped>
.own-capacity { display:grid; gap:21px; min-width:0; color:#3c5274; }
.capacity-stats { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); gap:18px; }
.capacity-stats article { display:flex; align-items:center; gap:15px; border:1px solid #e1e9f5; background:#fff; border-radius:14px; padding:24px; min-width:0; }
.capacity-stat-icon { display:grid; place-items:center; width:45px; height:45px; border-radius:12px; flex:none; }.capacity-stat-icon svg { width:25px; height:25px; }
.students { background:#edf3ff; color:#4776d7; }.maximum { background:#f2edff; color:#8c74c7; }.remaining { background:#edf8f2; color:#5b9b80; }
.capacity-stats h3 { margin:0 0 8px; font-size:12px; color:#6d819d; font-weight:500; }.capacity-stats p { margin:0; font-size:13px; white-space:nowrap; color:#586f92; }.capacity-stats strong { font-size:24px; color:#294266; font-weight:700; letter-spacing:-.7px; }
.capacity-columns { display:grid; grid-template-columns:1fr 1fr; gap:20px; min-width:0; }.capacity-card { min-width:0; background:#fff; border:1px solid #e1e9f5; border-radius:15px; padding:26px; }.capacity-card h3 { margin:0 0 24px; font-size:18px; color:#30496b; line-height:1.5; }
.capacity-card label { display:block; font-size:12px; font-weight:600; margin-bottom:10px; color:#617897; }.capacity-card input { width:100%; min-width:0; border:1px solid #d6e1f0; border-radius:9px; background:#fff; color:#395578; padding:12px 13px; min-height:46px; font-size:14px; }.capacity-card input:focus { outline:3px solid #e5edff; border-color:#9db9eb; }.capacity-card input[aria-invalid=true] { border-color:#cb8b9a; }
.capacity-hint,.capacity-draft-note { margin:10px 0 0; font-size:12px; color:#687e9c; line-height:1.7; }.capacity-validation { min-height:0; color:#b16e7b; font-size:12px; line-height:1.6; margin:7px 0 0; }.capacity-validation:empty { display:none; }
.capacity-buttons { display:flex; align-items:center; flex-wrap:wrap; gap:11px; margin-top:29px; }.capacity-primary,.capacity-secondary { display:flex; justify-content:center; align-items:center; min-height:41px; padding:10px 18px; border-radius:8px; background:#356bd4; color:#fff; font-weight:600; font-size:12px; cursor:pointer; border:1px solid #356bd4; }.capacity-primary:hover:not(:disabled) { background:#2b5dbe; }.capacity-secondary { border-color:#cfddf2; color:#5278b8; background:#fff; }.capacity-secondary:hover:not(:disabled) { background:#f4f7ff; }
.own-capacity button:disabled { opacity:.45; cursor:not-allowed; }.own-capacity input:disabled { background:#f7f9fc; }
.usage-heading { display:flex; align-items:center; justify-content:space-between; gap:16px; }.usage-heading h3 { margin-bottom:23px; }.capacity-reload { display:grid; place-items:center; width:33px; height:33px; padding:6px; border:0; background:#f6f9ff; border-radius:8px; color:#8fa7cc; cursor:pointer; margin-bottom:20px; }.capacity-reload svg { width:18px; height:18px; }
.usage-track { height:9px; background:#e8eef8; border-radius:8px; overflow:hidden; }.usage-track>span { display:block; height:100%; background:#447ee2; border-radius:8px; }.usage-track.over>span { background:#c67688; }
.usage-caption { display:flex; justify-content:space-between; align-items:center; gap:12px; flex-wrap:wrap; margin-top:21px; }.usage-caption p { margin:0; color:#687e9c; font-size:12px; }.usage-caption strong { font-size:21px; color:#39577c; font-weight:650; letter-spacing:-.5px; }.usage-badge { display:inline-block; background:#f1f4f9; color:#8b9aad; padding:6px 10px; border-radius:7px; font-size:11px; line-height:1.5; }.usage-badge.available { background:#edf8f2; color:#568e76; }.usage-badge.full { background:#fff7e9; color:#b18b4a; }.usage-badge.over { background:#fff1f4; color:#b8687c; }
.capacity-info { display:flex; align-items:flex-start; gap:10px; margin-top:24px; padding:14px; background:#f0f5ff; border-radius:9px; }.capacity-info svg { width:19px; height:19px; flex:none; color:#6c96d8; margin-top:1px; }.capacity-info p { margin:0; color:#607d9f; font-size:12px; line-height:1.7; }
.capacity-error,.capacity-success { margin:14px 0 0; padding:11px 13px; background:#fff5f7; border:1px solid #efd0d9; color:#a46d7b; border-radius:8px; font-size:12px; line-height:1.7; }.capacity-success { background:#f2faf5; color:#5b8e75; border-color:#d3e8dd; }
.capacity-state { padding:27px; border:1px solid #e1e9f5; border-radius:14px; background:#fff; color:#8a9bb2; font-size:14px; line-height:1.6; }.capacity-state p { margin:0 0 16px; }
.own-capacity svg { fill:none; stroke:currentColor; stroke-width:1.7; stroke-linecap:round; stroke-linejoin:round; }.own-capacity button:focus-visible { outline:3px solid #adc7f7; outline-offset:3px; }
@media(max-width:1100px) { .capacity-stats article { padding:20px 16px; gap:11px; }.capacity-stat-icon { width:38px; height:38px; }.capacity-stats strong { font-size:21px; }.capacity-columns { grid-template-columns:1fr; } }
@media(max-width:600px) { .capacity-stats { grid-template-columns:1fr; gap:12px; }.capacity-stats article { padding:18px; }.capacity-stats h3 { margin-bottom:5px; }.capacity-card { padding:22px 19px; }.capacity-card h3 { font-size:17px; }.capacity-card input { font-size:16px; }.capacity-buttons { gap:10px; }.capacity-buttons button { flex:1; padding:10px 12px; }.usage-caption strong { font-size:20px; } }
</style>
