<script setup lang="ts">
import { computed,nextTick,onMounted,onUnmounted,ref,watch } from 'vue'
import { useRoute } from 'vue-router'
import { useAuthStore } from '../stores/auth'
import { staffTopicHubApi,type StaffRequest } from '../features/topicHub/staffTopicHub.api'
import { dateVN,historyStatus,initials,requestLabel,requestStatusNames,requestTitle } from '../features/topicHub/presentation'
import { supervisionApi } from '../features/supervision/supervision.api'
import { topicregistrationsApi } from '../features/topicregistrations/topicregistrations.api'
import { HttpError } from '../api/client'
import { matchesListSearch } from '../utils/listSearch'
import StaffTopicDialog from './StaffTopicDialog.vue'
const props=defineProps<{history:boolean}>(),auth=useAuthStore(),route=useRoute()
const rows=ref<StaffRequest[]>([]),loading=ref(false),busy=ref(false),error=ref(''),success=ref(''),query=ref(''),status=ref(''),page=ref(1)
const detail=ref<StaffRequest|null>(null),decision=ref<{row:StaffRequest;kind:'accept'|'reject'|'revision'}|null>(null),reason=ref(''),decisionError=ref('')
const pool=computed(()=>props.history?rows.value.filter(historyStatus):rows.value)
const filtered=computed(()=>pool.value.filter(r=>(!status.value||r.status===status.value)&&matchesListSearch({student:r.studentName,code:r.studentCode,title:requestTitle(r),original:r.topicTitle,lecturer:r.lecturerName,period:r.periodName,status:requestLabel(r)},query.value)))
const pages=computed(()=>Math.max(1,Math.ceil(filtered.value.length/10)))
const visible=computed(()=>filtered.value.slice((page.value-1)*10,page.value*10))
const choices=computed(()=>Object.entries(requestStatusNames).filter(([key])=>!props.history||['ACCEPTED','REJECTED','CANCELLED'].includes(key)))
const canAct=(r:StaffRequest)=>!props.history&&auth.role==='Lecturer'&&r.canReview&&r.status==='PENDING'&&(r.source==='registration'||r.lecturerUserId===auth.currentUser?.userId)
const message=(e:unknown)=>e instanceof HttpError&&e.payload?.message?e.payload.message:'Chưa tải được yêu cầu. Vui lòng thử lại.'
let controller:AbortController|undefined,disposed=false,sequence=0
async function load(){
  controller?.abort();const request=new AbortController(),version=++sequence;controller=request;loading.value=true;error.value='';rows.value=[]
  try{const result=await staffTopicHubApi.requests(request.signal);if(disposed||request.signal.aborted||version!==sequence)return;rows.value=result;page.value=Math.min(page.value,pages.value);await openFromLink()}
  catch(e){if(!disposed&&!request.signal.aborted&&version===sequence)error.value=message(e)}finally{if(!disposed&&version===sequence)loading.value=false}
}
async function openFromLink(){
  const id=route.query.requestId;if(typeof id!=='string'||!id)return
  const row=pool.value.find(r=>r.id===id);if(!row)return
  status.value='';query.value='';page.value=Math.floor(pool.value.indexOf(row)/10)+1;detail.value=row
  await nextTick()
}
watch(()=>route.query.requestId,()=>{if(!loading.value)void openFromLink()})
watch([query,status],()=>{page.value=1})
function start(row:StaffRequest,kind:'accept'|'reject'|'revision'){
  if(busy.value||!canAct(row)||kind==='revision'&&(!row.isCombined||row.source!=='request'))return
  detail.value=null;decision.value={row,kind};reason.value='';decisionError.value=''
}
async function submit(){
  const action=decision.value;if(!action||busy.value||!canAct(action.row))return
  if(action.kind!=='accept'&&action.row.source==='request'&&!reason.value.trim()){decisionError.value='Vui lòng nhập nội dung phản hồi.';return}
  busy.value=true;decisionError.value='';success.value='';error.value=''
  try{
    if(action.row.source==='registration'){
      if(action.kind==='accept')await topicregistrationsApi.accept(action.row.id)
      else await topicregistrationsApi.reject(action.row.id)
    }else if(action.kind==='accept')await supervisionApi.accept(action.row.id)
    else if(action.kind==='revision')await supervisionApi.revision(action.row.id,reason.value.trim())
    else await supervisionApi.reject(action.row.id,reason.value.trim())
    if(disposed)return
    decision.value=null
    success.value=action.kind==='accept'?(action.row.source==='request'?'Đã đồng ý hướng dẫn. Chờ sinh viên xác nhận lựa chọn.':'Đã duyệt đăng ký đề tài theo quy trình cũ.'):action.kind==='revision'?'Đã gửi yêu cầu chỉnh sửa cho sinh viên.':'Đã từ chối yêu cầu.'
    await load()
  }catch(e){
    if(disposed)return
    decisionError.value=message(e)
    if(e instanceof HttpError&&(e.status===409||e.status===403||e.status===404)){
      const notice=decisionError.value;decision.value=null;await load();error.value=notice+' Danh sách đã được tải lại; chưa áp dụng thao tác vừa chọn.'
    }
  }finally{if(!disposed)busy.value=false}
}
onMounted(load)
onUnmounted(()=>{disposed=true;sequence++;controller?.abort()})
</script>
<template>
<article class="staff-card staff-requests" :aria-busy="loading||busy">
  <div class="staff-card-heading"><h3>{{history?'Lịch sử đăng ký':auth.role==='Admin'?'Yêu cầu hướng dẫn':'Yêu cầu gửi đến bạn'}}</h3><button type="button" class="staff-button" :disabled="loading||busy" @click="load">{{loading?'Đang tải…':'Làm mới'}}</button></div>
  <div class="staff-toolbar"><label class="staff-search"><span>Tìm kiếm {{history?'lịch sử đăng ký':'yêu cầu hướng dẫn'}}</span><input v-model="query" type="search" placeholder="Tìm sinh viên hoặc tên đề tài…" :disabled="busy"></label><label><span>Trạng thái</span><select v-model="status" aria-label="Trạng thái yêu cầu" :disabled="busy"><option value="">Tất cả trạng thái</option><option v-for="[key,label] in choices" :key="key" :value="key">{{label}}</option></select></label></div>
  <p v-if="success" class="staff-success" role="status">{{success}}</p><p v-if="error" class="staff-alert" role="alert">{{error}} <button v-if="!rows.length" type="button" class="staff-button" :disabled="loading||busy" @click="load">Thử lại</button></p>
  <p v-if="loading" class="staff-empty" role="status">Đang tải {{history?'lịch sử đăng ký':'yêu cầu hướng dẫn'}}…</p>
  <template v-else-if="!error||rows.length">
    <div class="staff-count"><span role="status">Hiển thị {{visible.length}} / {{filtered.length}} {{history?'đăng ký':'yêu cầu'}}</span><button v-if="query||status" class="staff-text-button" type="button" @click="query='';status=''">Xóa bộ lọc</button></div>
    <p v-if="!filtered.length" class="staff-empty">{{query||status?'Không tìm thấy kết quả phù hợp.':history?'Chưa có đăng ký đã xử lý.':'Chưa có yêu cầu hướng dẫn.'}}</p>
    <div v-else class="staff-scroll" role="region" :aria-label="history?'Lịch sử đăng ký':'Danh sách yêu cầu hướng dẫn'" tabindex="0"><table><thead><tr><th scope="col">Sinh viên</th><th scope="col">Đề tài</th><th scope="col">{{history?'Ngày cập nhật':'Ngày gửi'}}</th><th scope="col">{{history?'Kết quả':'Trạng thái'}}</th><th scope="col">Thao tác</th></tr></thead><tbody><tr v-for="r in visible" :key="r.source+'-'+r.id" :class="{'staff-highlight':route.query.requestId===r.id}"><td><div class="staff-person"><span class="staff-avatar" aria-hidden="true">{{initials(r.studentName)}}</span><div><strong>{{r.studentName}}</strong><small>{{r.studentCode||'Chưa có mã SV'}}</small><small v-if="auth.role==='Admin'">GV: {{r.lecturerName||'Chưa xác nhận'}}</small></div></div></td><td class="staff-request-title"><strong>{{requestTitle(r)}}</strong><button type="button" class="staff-text-button" :disabled="busy" @click="detail=r">{{r.isCombined?'▤ Xem đề xuất':'▤ Xem nội dung'}}</button><small v-if="r.source==='registration'">Đăng ký đề tài cũ</small></td><td>{{dateVN(history?r.updatedAt:r.createdAt)}}</td><td><span class="staff-badge" :class="r.status">{{requestLabel(r)}}</span></td><td><div class="staff-buttons"><button type="button" class="staff-button" :disabled="busy" @click="detail=r">Xem chi tiết</button><RouterLink v-if="r.projectId" class="staff-link" :to="{path:'/project-hub',query:{tab:'progress',projectId:r.projectId}}">Xem đồ án →</RouterLink><template v-if="canAct(r)"><button type="button" class="staff-button primary" :disabled="busy" @click="start(r,'accept')">{{r.source==='registration'?'Duyệt đề tài':'Đồng ý'}}</button><button v-if="r.isCombined&&r.source==='request'" type="button" class="staff-button" :disabled="busy" @click="start(r,'revision')">Yêu cầu sửa</button><button type="button" class="staff-button danger" :disabled="busy" @click="start(r,'reject')">Từ chối</button></template></div></td></tr></tbody></table></div>
    <div class="staff-table-footer"><p v-if="history" class="staff-muted">Các đăng ký đã xử lý được lưu để tra cứu. Ngày cập nhật là lần thay đổi gần nhất.</p><nav class="staff-pagination" :aria-label="history?'Phân trang lịch sử':'Phân trang yêu cầu'"><button type="button" class="staff-button" :disabled="busy||page===1" aria-label="Trang trước" @click="page--">‹</button><span>Trang {{page}} / {{pages}}</span><button type="button" class="staff-button" :disabled="busy||page>=pages" aria-label="Trang sau" @click="page++">›</button></nav></div>
  </template>
</article>
<StaffTopicDialog v-if="detail" :title="detail.isCombined?'Đề xuất và chi tiết yêu cầu':'Chi tiết đăng ký'" :busy="busy" @close="detail=null"><div class="staff-dialog-body"><h4>{{requestTitle(detail)}}</h4><span class="staff-badge" :class="detail.status">{{requestLabel(detail)}}</span><dl class="staff-details"><div><dt>Sinh viên</dt><dd>{{detail.studentName}} · {{detail.studentCode||'Chưa có mã SV'}}</dd></div><div><dt>Giảng viên</dt><dd>{{detail.lecturerName||'Chưa xác nhận giảng viên'}}</dd></div><div><dt>Ngày gửi / Cập nhật gần nhất</dt><dd>{{dateVN(detail.createdAt)}} / {{dateVN(detail.updatedAt)}}</dd></div><div><dt>Đợt đăng ký</dt><dd>{{detail.periodName}}</dd></div><div><dt>Mô tả</dt><dd>{{(detail.isCombined?detail.draftDescription:detail.description)||'Chưa cập nhật'}}</dd></div><div><dt>Mục tiêu</dt><dd>{{(detail.isCombined?detail.draftObjective:detail.objective)||'Chưa cập nhật'}}</dd></div><div><dt>Nội dung dự kiến</dt><dd>{{(detail.isCombined?detail.draftExpectedContent:detail.expectedContent)||'Chưa cập nhật'}}</dd></div><div><dt>Công nghệ dự kiến</dt><dd>{{(detail.isCombined?detail.draftProposedTechnology:detail.proposedTechnology)||'Chưa cập nhật'}}</dd></div><div v-if="detail.rejectionReason"><dt>Phản hồi giảng viên</dt><dd>{{detail.rejectionReason}}</dd></div></dl><details v-if="detail.isCombined" class="staff-original"><summary>Xem đề tài gốc</summary><h4>{{detail.topicTitle}}</h4><p>{{detail.description}}</p><p>Mục tiêu: {{detail.objective||'Chưa cập nhật'}}</p><p>Nội dung: {{detail.expectedContent||'Chưa cập nhật'}}</p><p>Công nghệ: {{detail.proposedTechnology||'Chưa cập nhật'}}</p></details><p v-if="detail.status==='OFFERED'" class="staff-info">Giảng viên đã đồng ý. Chỉ khi sinh viên xác nhận lựa chọn thì hệ thống mới tạo đồ án và tính suất hướng dẫn.</p><p v-if="detail.status==='ACCEPTED'&&!detail.projectId" class="staff-muted">Chưa tìm thấy đồ án liên kết trong phạm vi được xem.</p><div class="staff-buttons"><RouterLink v-if="detail.projectId" class="staff-button primary" :to="{path:'/project-hub',query:{tab:'progress',projectId:detail.projectId}}">Xem đồ án →</RouterLink><template v-if="canAct(detail)"><button type="button" class="staff-button primary" @click="start(detail,'accept')">Đồng ý</button><button v-if="detail.isCombined&&detail.source==='request'" type="button" class="staff-button" @click="start(detail,'revision')">Yêu cầu sửa</button><button type="button" class="staff-button danger" @click="start(detail,'reject')">Từ chối</button></template></div></div></StaffTopicDialog>
<StaffTopicDialog v-if="decision" :title="decision.kind==='accept'?'Xác nhận đồng ý':decision.kind==='revision'?'Yêu cầu chỉnh sửa':'Từ chối yêu cầu'" :busy="busy" @close="decision=null"><form class="staff-dialog-body staff-form" @submit.prevent="submit"><h4>{{requestTitle(decision.row)}}</h4><p class="staff-muted">Sinh viên: {{decision.row.studentName}}</p><p v-if="decision.kind==='accept'" class="staff-info">{{decision.row.source==='request'?'Đồng ý hướng dẫn sinh viên này? Chưa tạo đồ án hoặc trừ suất; sinh viên cần xác nhận lựa chọn giảng viên.':'Duyệt đăng ký và khóa đề tài cho sinh viên theo quy trình đăng ký đề tài cũ.'}}</p><label v-if="decision.kind!=='accept'&&decision.row.source==='request'">{{decision.kind==='revision'?'Nội dung cần chỉnh sửa':'Lý do từ chối'}}<textarea v-model="reason" maxlength="2000" required :disabled="busy"></textarea></label><p v-if="decision.kind==='reject'&&decision.row.source==='registration'" class="staff-info">Xác nhận từ chối đăng ký đề tài theo quy trình cũ?</p><p v-if="decisionError" class="staff-alert" role="alert">{{decisionError}}</p><div class="staff-buttons"><button type="submit" class="staff-button primary" :disabled="busy||(decision.kind!=='accept'&&decision.row.source==='request'&&!reason.trim())">{{busy?'Đang xử lý…':'Xác nhận'}}</button><button type="button" class="staff-button" :disabled="busy" @click="decision=null">Hủy</button></div></form></StaffTopicDialog>
</template>
