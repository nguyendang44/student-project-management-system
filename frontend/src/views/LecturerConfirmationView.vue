<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue'
import { onBeforeRouteLeave, useRoute } from 'vue-router'
import AppIcon from '../components/AppIcon.vue'
import { useAuthStore } from '../stores/auth'
import { HttpError } from '../api/client'
import { supervisionApi, type LecturerRequestV06, type ProjectV06 } from '../features/supervision/supervision.api'
const auth=useAuthStore(),route=useRoute()
const requests=ref<LecturerRequestV06[]>([]), projects=ref<ProjectV06[]>([]), selectedProjectId=ref('')
const loading=ref(true), busy=ref(false), error=ref(''), success=ref(''), failed=ref(false), selectedOnServer=ref(false)
const activeProjects=computed(()=>projects.value.filter(p=>p.status!=='CANCELLED'))
const official=computed(()=>activeProjects.value.find(p=>p.id===selectedProjectId.value) ?? activeProjects.value[0])
const accepted=computed(()=>requests.value.filter(r=>r.status==='ACCEPTED'))
const selectedRequest=computed(()=>requests.value.find(r=>r.id===official.value?.acceptedLecturerRequestId && r.status==='ACCEPTED' && r.studentUserId===official.value?.studentUserId && r.lecturerUserId===official.value?.lecturerUserId))
const offers=computed(()=>requests.value.filter(r=>r.status==='OFFERED'))
const pending=computed(()=>requests.value.filter(r=>r.status==='PENDING'))
const revisions=computed(()=>requests.value.filter(r=>r.status==='REVISION_REQUIRED'))
const confirmedButMissing=computed(()=>!official.value && (selectedOnServer.value || accepted.value.length>0))
const isActive=computed(()=>official.value && ['REGISTERED','DRAFT','IN_PROGRESS'].includes(official.value.status))
const step=computed(()=>official.value || confirmedButMissing.value ? 3 : offers.value.length ? 2 : requests.value.some(r=>['PENDING','REVISION_REQUIRED'].includes(r.status)) ? 1 : 0)
const dialog=ref<HTMLDialogElement>(), modalOffer=ref<LecturerRequestV06|null>(null), mode=ref<'proposal'|'details'|'confirm'>('details')
let disposed=false, sequence=0
const title=(r:LecturerRequestV06)=>(r.isCombined ? r.draftTitle : null) || r.topicTitle
const initials=(name:string)=>name.trim().split(/\s+/).filter(Boolean).slice(-2).map(s=>s[0]).join('').toUpperCase()
const time=(value:string)=>new Intl.DateTimeFormat('vi-VN',{timeZone:'Asia/Ho_Chi_Minh',dateStyle:'short',timeStyle:'short',hour12:false}).format(new Date(value))
const statusName=(value:string)=>({REGISTERED:'Đã đăng ký',DRAFT:'Bản nháp',IN_PROGRESS:'Đang thực hiện',COMPLETED:'Đã hoàn thành',CANCELLED:'Đã hủy'}[value] ?? value)
function failure(e:unknown) {
  if(e instanceof HttpError && e.status===409)return 'Lời đồng ý không còn có thể xác nhận: giảng viên có thể đã hết suất, đề tài đã thay đổi hoặc bạn đã có hướng dẫn chính thức. Danh sách vừa được tải lại; hãy kiểm tra trước khi chọn.'
  return e instanceof Error ? e.message : 'Chưa tải được dữ liệu hướng dẫn.'
}
async function load(internal=false) {
  if(busy.value && !internal)return
  const version=++sequence;loading.value=true;failed.value=false
  const data=await Promise.allSettled([supervisionApi.requests(),supervisionApi.projects()])
  if(disposed || version!==sequence)return
  const messages:string[]=[]
  if(data[0].status==='fulfilled')requests.value=data[0].value;else messages.push('Yêu cầu hướng dẫn: '+failure(data[0].reason))
  if(data[1].status==='fulfilled')projects.value=data[1].value;else messages.push('Đồ án: '+failure(data[1].reason))
  failed.value=messages.length>0
  if(messages.length)error.value=messages.join(' · ')
  const incoming=typeof route.query.projectId==='string'?route.query.projectId:''
  selectedProjectId.value=activeProjects.value.find(p=>p.id===selectedProjectId.value)?.id ?? activeProjects.value.find(p=>p.id===incoming)?.id ?? activeProjects.value[0]?.id ?? ''
  if(official.value)selectedOnServer.value=false
  loading.value=false
  if(modalOffer.value && !offers.value.some(r=>r.id===modalOffer.value?.id))close()
  await nextTick()
  const target=typeof route.query.requestId==='string'?offers.value.find(o=>o.id===route.query.requestId):null
  if(target)document.getElementById('offer-'+target.id)?.scrollIntoView({block:'center'})
}
async function refresh(){error.value='';success.value='';await load()}
async function show(offer:LecturerRequestV06,next:'proposal'|'details'|'confirm') {
  if(loading.value || busy.value || failed.value || official.value || confirmedButMissing.value)return
  modalOffer.value=offer;mode.value=next;await nextTick();dialog.value?.showModal()
}
function close(){if(!busy.value){dialog.value?.close();modalOffer.value=null}}
async function confirm() {
  if(busy.value || loading.value || failed.value || official.value || confirmedButMissing.value || mode.value!=='confirm' || !modalOffer.value)return
  const id=modalOffer.value.id
  busy.value=true;error.value='';success.value=''
  try{
    const result=await supervisionApi.selectOffer(id)
    if(disposed)return
    selectedOnServer.value=true;selectedProjectId.value=result.projectId || ''
    dialog.value?.close();modalOffer.value=null
    success.value='Đã xác nhận giảng viên. Đang tải thông tin đồ án chính thức.'
    await load(true)
    if(!disposed && official.value)success.value='Đã xác nhận giảng viên hướng dẫn và tạo đồ án.'
  }catch(e){
    if(disposed)return
    const message=failure(e);dialog.value?.close();modalOffer.value=null
    await load(true)
    if(!disposed)error.value=message
  }finally{if(!disposed)busy.value=false}
}
watch(()=>route.query.requestId,async()=>{await nextTick();const id=offers.value.find(r=>r.id===route.query.requestId)?.id;if(id)document.getElementById('offer-'+id)?.scrollIntoView({block:'center'})})
onMounted(()=>void load())
onUnmounted(()=>{disposed=true;sequence++;dialog.value?.close()})
onBeforeRouteLeave(()=>!busy.value)
</script>
<template>
<section class="lecturer-confirmation">
  <header class="lc-heading"><div><h2>Xác nhận giảng viên</h2><p>{{ official ? 'Thông tin hướng dẫn chính thức của bạn.' : 'Chọn giảng viên đã đồng ý để xác nhận hướng dẫn chính thức.' }}</p></div><button class="lc-button" :disabled="loading || busy" @click="refresh"><AppIcon name="automation" :size="17" />{{ loading ? 'Đang tải…' : 'Làm mới' }}</button></header>
  <p v-if="error" class="lc-notice lc-error" role="alert">{{error}}</p>
  <p v-if="success" class="lc-notice lc-success" role="status">{{success}}</p>
  <p v-if="loading && !official" class="lc-loading" role="status">Đang kiểm tra lời đồng ý và đồ án của bạn…</p>
  <template v-if="!loading || official">
    <ol class="lc-steps" aria-label="Tiến trình xác nhận hướng dẫn"><li v-for="(label,i) in ['Gửi yêu cầu','Giảng viên đồng ý','Bạn xác nhận']" :key="label" :class="{done:step>i,active:step===i}" :aria-current="step===i?'step':undefined"><b aria-hidden="true">{{step>i?'✓':i+1}}</b><span>{{label}}</span></li></ol>
    <template v-if="official">
      <div class="lc-notice lc-success"><AppIcon name="lecturerconfirmation" :size="24" /><div><strong>{{selectedRequest ? 'Bạn đã xác nhận giảng viên hướng dẫn' : 'Đồ án của bạn đã có giảng viên hướng dẫn'}}</strong><p>{{isActive ? 'Bạn có thể mở đồ án để lập kế hoạch và theo dõi công việc.' : 'Xem thông tin đồ án và lịch sử hướng dẫn của bạn.'}}</p></div></div>
      <label v-if="activeProjects.length>1" class="lc-project-picker">Đồ án đã có hướng dẫn<select v-model="selectedProjectId" :disabled="loading || busy"><option v-for="p in activeProjects" :key="p.id" :value="p.id">{{p.topicTitle}} · {{p.lecturerName}}</option></select></label>
      <article class="lc-card"><div class="lc-card-heading"><h3>Giảng viên hướng dẫn chính thức</h3><span class="lc-badge green">Đã có hướng dẫn</span></div>
        <div class="lc-person"><span class="lc-avatar">{{initials(official.lecturerName)}}</span><div><h4>{{official.lecturerName}}</h4><p>{{official.lecturerSpecialty || selectedRequest?.lecturerSpecialty || 'Chưa cập nhật chuyên môn'}}</p><p v-if="official.lecturerEmail || selectedRequest?.lecturerEmail">{{official.lecturerEmail || selectedRequest?.lecturerEmail}}</p></div></div>
        <dl class="lc-facts"><dt>Đề tài</dt><dd>{{official.topicTitle}}</dd><dt>Sinh viên</dt><dd>{{official.studentName}}</dd><dt>{{selectedRequest?.updatedAt ? 'Ngày xác nhận' : 'Ngày tạo đồ án'}}</dt><dd>{{time(selectedRequest?.updatedAt || official.createdAt)}}</dd><dt>Trạng thái đồ án</dt><dd><span class="lc-badge">{{statusName(official.status)}}</span></dd></dl>
        <div class="lc-actions"><RouterLink class="lc-button primary" :to="{path:'/project-hub',query:{projectId:official.id,tab:'projects'}}">Mở đồ án →</RouterLink><RouterLink class="lc-button" :to="{path:'/topic-hub',query:{tab:'registrations'}}">Xem lịch sử đăng ký</RouterLink></div>
      </article>
      <article v-if="isActive" class="lc-card"><h3>Bước tiếp theo</h3><ol class="lc-next"><li><span>Lập kế hoạch Milestone</span><RouterLink :to="{path:'/project-hub',query:{projectId:official.id,tab:'milestones'}}">Mở kế hoạch →</RouterLink></li><li><span>Liên kết repository GitHub</span><RouterLink :to="{path:'/ai-analysis',query:{projectId:official.id,tab:'repositories'}}">Liên kết GitHub →</RouterLink></li><li><span>Ghi nhật ký hướng dẫn</span><RouterLink :to="{path:'/guidance',query:{projectId:official.id}}">Mở nhật ký →</RouterLink></li></ol></article>
      <p v-if="selectedRequest && !failed" class="lc-footnote">Việc chọn giảng viên đã hoàn tất. Xem trạng thái các yêu cầu còn lại trong Đề tài và đăng ký.</p>
    </template>
    <article v-else-if="failed" class="lc-card lc-empty"><AppIcon name="errors" :size="32" /><h3>Chưa xác định được trạng thái hướng dẫn</h3><p>Hãy tải lại trước khi chọn giảng viên. Lỗi tải dữ liệu không có nghĩa là bạn chưa có người hướng dẫn.</p><button class="lc-button" :disabled="loading || busy" @click="refresh">Thử lại</button></article>
    <article v-else-if="confirmedButMissing" class="lc-card lc-empty"><AppIcon name="lecturerconfirmation" :size="36" /><h3>Đã có yêu cầu hướng dẫn được xác nhận</h3><p>Chưa có đồ án đang hoạt động để hiển thị. Hãy làm mới hoặc kiểm tra lịch sử đăng ký trước khi gửi yêu cầu khác.</p><div class="lc-actions"><button class="lc-button" :disabled="loading || busy" @click="refresh">Tải lại đồ án</button><RouterLink class="lc-button primary" to="/topic-hub?tab=registrations">Xem lịch sử đăng ký</RouterLink></div></article>
    <template v-else-if="offers.length">
      <p class="lc-notice lc-info" role="status"><AppIcon name="notifications" :size="20" />Bạn có {{offers.length}} lời đồng ý hướng dẫn. Chọn một giảng viên để tiếp tục.</p>
      <article class="lc-card"><div class="lc-card-heading"><h3>Giảng viên đã đồng ý nhận bạn</h3><span class="lc-count">{{offers.length}}</span></div>
        <div v-for="offer in offers" :id="'offer-'+offer.id" :key="offer.id" class="lc-offer" :class="{target:route.query.requestId===offer.id}">
          <div class="lc-person"><span class="lc-avatar">{{initials(offer.lecturerName)}}</span><div><h4>{{offer.lecturerName}}</h4><p>{{offer.lecturerSpecialty || 'Chưa cập nhật chuyên môn'}}</p><p v-if="offer.lecturerEmail">{{offer.lecturerEmail}}</p><span class="lc-badge green">✓ Đã đồng ý</span><small>{{offer.updatedAt ? 'Đồng ý lúc ' + time(offer.updatedAt) : 'Yêu cầu gửi ' + time(offer.createdAt)}}</small></div></div>
          <div class="lc-proposal"><small>Đề tài đề xuất</small><strong>{{title(offer)}}</strong><button :disabled="busy || loading" class="lc-text-button" @click="show(offer,'proposal')">Xem đề xuất →</button></div>
          <div class="lc-offer-actions"><button class="lc-button primary" :disabled="busy || loading" @click="show(offer,'confirm')">Chọn giảng viên này</button><button class="lc-button" :disabled="busy || loading" @click="show(offer,'details')">Xem chi tiết</button></div>
        </div>
        <p class="lc-notice lc-warning">Khi xác nhận, hệ thống tạo đồ án và hủy các yêu cầu đang chờ còn lại. Suất hướng dẫn được kiểm tra lại lúc xác nhận.</p>
        <div class="lc-links"><RouterLink to="/topic-hub?tab=requests">Xem yêu cầu đã gửi →</RouterLink><RouterLink to="/lecturer-hub?tab=directory">Tra cứu giảng viên →</RouterLink></div>
      </article>
    </template>
    <article v-else class="lc-card lc-empty"><AppIcon name="lecturerconfirmation" :size="42" /><h3>{{ pending.length ? 'Đang chờ giảng viên phản hồi' : revisions.length ? 'Đề xuất cần được chỉnh sửa' : 'Chưa có lời đồng ý hướng dẫn' }}</h3><p>{{pending.length ? `Bạn có ${pending.length} yêu cầu đang chờ phản hồi.` : revisions.length ? `Có ${revisions.length} yêu cầu cần chỉnh sửa theo góp ý của giảng viên.` : 'Theo dõi yêu cầu đã gửi hoặc tìm giảng viên phù hợp để đăng ký hướng dẫn.'}}</p><div class="lc-actions"><RouterLink class="lc-button primary" to="/topic-hub?tab=requests">Xem yêu cầu đã gửi</RouterLink><RouterLink class="lc-button" to="/lecturer-hub?tab=directory">Tra cứu giảng viên</RouterLink></div></article>
  </template>
  <dialog ref="dialog" class="lc-dialog" aria-labelledby="lc-modal-title" @cancel="busy ? $event.preventDefault() : close()" @click="($event.target===dialog) && close()">
    <template v-if="modalOffer"><header><h3 id="lc-modal-title">{{mode==='confirm'?'Xác nhận lựa chọn hướng dẫn':mode==='proposal'?'Đề xuất của bạn':'Chi tiết lời đồng ý'}}</h3><button class="lc-icon-button" :disabled="busy" aria-label="Đóng" @click="close"><AppIcon name="close" /></button></header>
      <div class="lc-modal-body"><div class="lc-person"><span class="lc-avatar">{{initials(modalOffer.lecturerName)}}</span><div><h4>{{modalOffer.lecturerName}}</h4><p>{{modalOffer.lecturerSpecialty || 'Chưa cập nhật chuyên môn'}}</p><p v-if="modalOffer.lecturerEmail">{{modalOffer.lecturerEmail}}</p></div></div><h4>{{title(modalOffer)}}</h4>
        <template v-if="mode!=='confirm'"><dl class="lc-proposal-details"><dt>Mô tả</dt><dd>{{modalOffer.draftDescription || 'Chưa có mô tả trong yêu cầu này. Xem lại đề tài trong Đề tài và đăng ký.'}}</dd><dt>Mục tiêu</dt><dd>{{modalOffer.draftObjective || 'Chưa cập nhật'}}</dd><dt>Nội dung dự kiến</dt><dd>{{modalOffer.draftExpectedContent || 'Chưa cập nhật'}}</dd><dt>Công nghệ đề xuất</dt><dd>{{modalOffer.draftProposedTechnology || 'Chưa cập nhật'}}</dd><dt>Đợt đăng ký</dt><dd>{{modalOffer.periodName}}</dd></dl></template>
        <p v-else class="lc-notice lc-warning">Bạn chọn giảng viên và đề tài này làm hướng dẫn chính thức. Hệ thống sẽ khóa đề tài, tính một suất hướng dẫn, tạo đồ án và hủy các yêu cầu đang chờ còn lại. Giảng viên phải còn suất tại thời điểm xác nhận.</p>
      </div><footer><button class="lc-button" :disabled="busy" @click="close">{{mode==='confirm'?'Quay lại':'Đóng'}}</button><button v-if="mode==='confirm'" class="lc-button primary" :disabled="busy" @click="confirm">{{busy?'Đang xác nhận…':'Xác nhận giảng viên'}}</button><button v-else class="lc-button primary" :disabled="busy" @click="mode='confirm'">Chọn giảng viên này</button></footer>
    </template>
  </dialog>
</section>
</template>
<style src="../styles/lecturerConfirmation.css"></style>
