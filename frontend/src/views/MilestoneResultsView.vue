<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue'
import { onBeforeRouteLeave, onBeforeRouteUpdate, useRoute, useRouter } from 'vue-router'
import AppIcon from '../components/AppIcon.vue'
import { useAuthStore } from '../stores/auth'
import { HttpError } from '../api/client'
import { projectProgressApi, type ProjectV07, type MilestoneV07, type ProgressHistory } from '../features/progress/projectProgress.api'
import { milestoneCriteriaApi, type MilestoneAssessmentSummary } from '../features/progress/milestoneCriteria.api'
import { readResultLinks, safeResultUrl, writeResultLinks, type ResultLink } from '../features/progress/resultLinks'
import { percentText, sortMilestonePlan } from '../features/projectHub/projectHub.presentation'
import '../styles/milestoneResults.css'
const props=defineProps<{moduleId:string}>()
const auth=useAuthStore(),route=useRoute(),router=useRouter()
const evaluating=computed(()=>props.moduleId==='evaluations'),student=computed(()=>auth.role==='Student'),lecturerRole=computed(()=>auth.role==='Lecturer')
const heading=computed(()=>evaluating.value?'Đánh giá và nhận xét':student.value?'Nộp kết quả':'Kết quả sinh viên')
const projects=ref<ProjectV07[]>([]),milestones=ref<MilestoneV07[]>([]),projectId=ref(''),milestoneId=ref('')
const history=ref<ProgressHistory|null>(null),summary=ref<MilestoneAssessmentSummary|null>(null),summaryError=ref('')
const loading=ref(true),busy=ref(false),error=ref(''),success=ref(''),failed=ref(false)
const selectedSubmissionId=ref(''),query=ref(''),statusFilter=ref(''),page=ref(1),detailsOpen=ref(false)
const feedback=ref(''),decision=ref<'revise'|'approve'>('revise'),reviewError=ref('')
const resultSummary=ref(''),links=ref<ResultLink[]>([]),legacyReference=ref(''),formError=ref(''),saved=ref(false)
const project=computed(()=>projects.value.find(p=>p.id===projectId.value)),milestone=computed(()=>milestones.value.find(m=>m.id===milestoneId.value))
const submissions=computed(()=>history.value?.submissions || []),reviews=computed(()=>history.value?.reviews || [])
const latest=computed(()=>submissions.value.at(-1)),latestReview=computed(()=>reviews.value.at(-1))
const selected=computed(()=>submissions.value.find(s=>s.id===selectedSubmissionId.value))
const approved=computed(()=>milestone.value?.status==='APPROVED')
const active=computed(()=>!!project.value && ['DRAFT','REGISTERED','IN_PROGRESS'].includes(project.value.status))
const ready=computed(()=>!loading.value && !busy.value && !failed.value && !!history.value)
const canSubmit=computed(()=>ready.value && student.value && project.value?.studentUserId===auth.currentUser?.userId && active.value && milestone.value?.proposalStatus==='CONFIRMED' && !approved.value)
const canReview=computed(()=>ready.value && lecturerRole.value && project.value?.lecturerUserId===auth.currentUser?.userId && active.value && milestone.value?.proposalStatus==='CONFIRMED' && milestone.value.status==='SUBMITTED' && !!selected.value && selected.value.id===latest.value?.id)
const criterionEvidence=computed(()=>history.value?.criterionEvidence || [])
const latestApproval=computed(()=>reviews.value.filter(r=>r.isApproved).at(-1))
const evidenceLink=computed(()=>({path:'/progress',query:{projectId:projectId.value,milestoneId:milestoneId.value}}))
const statusName=(s:string)=>({PENDING:'Chưa bắt đầu',IN_PROGRESS:'Đang thực hiện',SUBMITTED:'Chờ đánh giá',REVISION_REQUIRED:'Cần chỉnh sửa',APPROVED:'Đã duyệt',REGISTERED:'Đã đăng ký',COMPLETED:'Đã hoàn thành',CANCELLED:'Đã hủy'}[s] || 'Chưa xác định')
const badge=(s:string)=>s==='APPROVED'?'green':s==='REVISION_REQUIRED'?'amber':'blue'
const date=(s:string|null|undefined)=>s && Number.isFinite(Date.parse(s))?new Intl.DateTimeFormat('vi-VN',{timeZone:'Asia/Ho_Chi_Minh',year:'numeric',month:'2-digit',day:'2-digit',hour:'2-digit',minute:'2-digit',hour12:false,hourCycle:'h23'}).format(new Date(s)):'Chưa có dữ liệu'
const day=(s:string|null|undefined)=>s && Number.isFinite(Date.parse(s))?new Intl.DateTimeFormat('vi-VN',{timeZone:'Asia/Ho_Chi_Minh',year:'numeric',month:'2-digit',day:'2-digit'}).format(new Date(s)):'Chưa đặt'
const normalize=(s:string)=>s.normalize('NFD').replace(/[\u0300-\u036f]/g,'').replace(/đ/gi,'d').toLowerCase().trim()
const message=(e:unknown)=>e instanceof HttpError?e.payload?.message || `Không thể xử lý yêu cầu (${e.status}).`:e instanceof Error?e.message:'Không thể tải dữ liệu.'
const number=(id:string)=>submissions.value.findIndex(s=>s.id===id)+1
const linkedReview=(id:string)=>reviews.value.filter(r=>r.submissionId===id).at(-1)
function submissionStatus(id:string){const r=linkedReview(id);return r?r.isApproved?'approved':'revise':id===latest.value?.id && milestone.value?.status==='SUBMITTED'?'pending':'unlinked'}
const submissionLabel=(id:string)=>({approved:'Đã duyệt',revise:'Cần chỉnh sửa',pending:'Chờ đánh giá',unlinked:'Chưa gắn đánh giá'}[submissionStatus(id)]!)
const filtered=computed(()=>[...submissions.value].reverse().filter(s=>normalize(s.resultSummary).includes(normalize(query.value)) && (!statusFilter.value || submissionStatus(s.id)===statusFilter.value)))
const pages=computed(()=>Math.max(1,Math.ceil(filtered.value.length/6))),rows=computed(()=>filtered.value.slice((page.value-1)*6,page.value*6))
watch([query,statusFilter],()=>page.value=1);watch(pages,n=>page.value=Math.min(page.value,n))
const snapshot=()=>JSON.stringify({resultSummary:resultSummary.value,links:links.value,legacyReference:legacyReference.value})
const clean=ref(snapshot()),reviewClean=ref('')
const dirty=computed(()=>snapshot()!==clean.value || feedback.value!==reviewClean.value)
let disposed=false,sequence=0,summaryAbort:AbortController|undefined
let submissionAttempt={body:'',id:''},reviewAttempt={body:'',id:''}
const draftKey=()=>`studentprojects.result-draft.v1.${auth.currentUser?.userId}.${milestoneId.value}`
function canLeave(){return !busy.value && (!dirty.value || window.confirm('Bạn có nội dung chưa lưu hoặc chưa gửi. Tiếp tục chuyển trang?'))}
async function syncQuery(){await router.replace({path:route.path,query:{projectId:projectId.value,milestoneId:milestoneId.value}})}
async function loadProjects(preserve=false){
  const seq=++sequence;loading.value=true;failed.value=false;error.value=''
  try{const data=await projectProgressApi.projects();if(disposed || seq!==sequence)return;projects.value=data
    const incoming=typeof route.query.projectId==='string'?route.query.projectId:''
    projectId.value=data.find(p=>p.id===projectId.value)?.id || data.find(p=>p.id===incoming)?.id || data[0]?.id || ''
    await loadMilestones(preserve)
  }catch(e){if(!disposed){error.value=message(e);failed.value=true;loading.value=false}}
}
async function loadMilestones(preserve=false){
  const seq=++sequence,pid=projectId.value;loading.value=true;failed.value=false;history.value=null;summary.value=null;summaryError.value='';summaryAbort?.abort()
  if(!pid){milestones.value=[];milestoneId.value='';loading.value=false;return}
  try{
    const data=await projectProgressApi.milestones(pid);if(disposed || seq!==sequence)return
    milestones.value=sortMilestonePlan(data)
    const incoming=typeof route.query.milestoneId==='string'?route.query.milestoneId:''
    milestoneId.value=data.find(m=>m.id===milestoneId.value)?.id || data.find(m=>m.id===incoming)?.id || milestones.value[0]?.id || ''
    const abort=new AbortController();summaryAbort=abort
    void milestoneCriteriaApi.summary(pid,abort.signal).then(data=>{if(!disposed && !abort.signal.aborted)summary.value=data}).catch(e=>{if(!disposed && !abort.signal.aborted)summaryError.value=message(e)})
    await loadHistory(preserve)
  }catch(e){if(!disposed && seq===sequence){error.value=message(e);failed.value=true;loading.value=false}}
}
async function loadHistory(preserve=false){
  const seq=++sequence,id=milestoneId.value;loading.value=true;failed.value=false;history.value=null
  if(!id){loading.value=false;return}
  try{
    const data=await projectProgressApi.history(id);if(disposed || seq!==sequence)return
    history.value=data;detailsOpen.value=!student.value || evaluating.value
    const incoming=typeof route.query.submissionId==='string'?route.query.submissionId:''
    selectedSubmissionId.value=data.submissions.find(s=>s.id===selectedSubmissionId.value)?.id || data.submissions.find(s=>s.id===incoming)?.id || data.submissions.at(-1)?.id || ''
    if(!preserve){
      const refs=readResultLinks(data.submissions.at(-1)?.documentReference)
      resultSummary.value=data.submissions.at(-1)?.resultSummary || '';links.value=refs.links;legacyReference.value=refs.legacy
      feedback.value='';decision.value='revise';reviewClean.value='';clean.value=snapshot();formError.value='';reviewError.value='';submissionAttempt={body:'',id:''};reviewAttempt={body:'',id:''}
    }
    try{saved.value=!!sessionStorage.getItem(draftKey())}catch{saved.value=false}
  }catch(e){if(!disposed && seq===sequence){error.value=message(e);failed.value=true}}
  finally{if(!disposed && seq===sequence)loading.value=false}
}
async function changeProject(event:Event){const target=event.target as HTMLSelectElement;if(!canLeave()){target.value=projectId.value;return}clean.value=snapshot();reviewClean.value=feedback.value;projectId.value=target.value;milestoneId.value='';selectedSubmissionId.value='';await syncQuery();await loadMilestones()}
async function changeMilestone(event:Event){const target=event.target as HTMLSelectElement;if(!canLeave()){target.value=milestoneId.value;return}clean.value=snapshot();reviewClean.value=feedback.value;milestoneId.value=target.value;selectedSubmissionId.value='';await syncQuery();await loadHistory()}
async function refresh(){if(!canLeave())return;success.value='';await loadProjects()}
function saveDraft(){try{sessionStorage.setItem(draftKey(),snapshot());saved.value=true;clean.value=snapshot();success.value='Đã lưu nháp trên tab trình duyệt này. Chưa nộp cho giảng viên.'}catch{formError.value='Trình duyệt không cho lưu bản nháp.'}}
function restoreDraft(){if(!canSubmit.value || !canLeave())return;try{const d=JSON.parse(sessionStorage.getItem(draftKey())||'null');if(!d || typeof d.resultSummary!=='string' || d.resultSummary.length>4000 || !Array.isArray(d.links) || d.links.length>5 || d.links.some((x:ResultLink)=>typeof x.label!=='string' || typeof x.url!=='string') || typeof d.legacyReference!=='string')throw new Error();resultSummary.value=d.resultSummary;links.value=d.links;legacyReference.value=d.legacyReference;clean.value=snapshot();success.value='Đã mở bản nháp. Kiểm tra nội dung trước khi nộp.'}catch{formError.value='Không thể mở bản nháp này.'}}
function addLink(){if(links.value.length<5)links.value.push({label:'',url:''})}
function attempt(body:string,kind:'submit'|'review'){const old=kind==='submit'?submissionAttempt:reviewAttempt;if(old.body!==body){old.body=body;old.id=crypto.randomUUID()}return old.id}
async function submit(){
  if(!canSubmit.value)return
  formError.value='';success.value='';error.value=''
  if(!resultSummary.value.trim() || resultSummary.value.trim().length>4000){formError.value='Nhập tóm tắt kết quả từ 1 đến 4000 ký tự.';return}
  let reference:string;try{reference=writeResultLinks(links.value,legacyReference.value)}catch(e){formError.value=message(e);return}
  const id=milestoneId.value,body=JSON.stringify({id,summary:resultSummary.value.trim(),reference}),requestId=attempt(body,'submit');busy.value=true
  try{await projectProgressApi.submit(id,resultSummary.value.trim(),reference,requestId);if(disposed)return
    try{sessionStorage.removeItem(draftKey())}catch{}saved.value=false;clean.value=snapshot();busy.value=false;selectedSubmissionId.value=''
    await loadProjects();success.value='Đã nộp kết quả cho giảng viên. Bản nộp chưa tự xác nhận hoàn thành Milestone.'
  }catch(e){const text=message(e);busy.value=false;if(e instanceof HttpError && [404,409].includes(e.status))await loadProjects(true);error.value=text}finally{busy.value=false}
}
async function review(){
  if(!canReview.value || !selected.value)return
  reviewError.value='';error.value='';success.value=''
  if(feedback.value.trim().length>4000 || decision.value==='revise' && !feedback.value.trim()){reviewError.value='Cần nhập nhận xét khi yêu cầu chỉnh sửa, tối đa 4000 ký tự.';return}
  const id=milestoneId.value,sid=selected.value.id,isApproved=decision.value==='approve',text=feedback.value.trim()
  const requestId=attempt(JSON.stringify({id,sid,isApproved,text}),'review');busy.value=true
  try{await projectProgressApi.review(id,isApproved,text,sid,requestId);if(disposed)return
    reviewClean.value=feedback.value;clean.value=snapshot();busy.value=false;await loadProjects()
    success.value=isApproved?'Đã phê duyệt Milestone theo quy tắc xác nhận hiện có.':'Đã gửi yêu cầu chỉnh sửa cho bản nộp này.'
  }catch(e){const text=message(e);busy.value=false;if(e instanceof HttpError && [404,409].includes(e.status))await loadProjects(true);error.value=text}finally{busy.value=false}
}
function selectSubmission(event:Event){const target=event.target as HTMLSelectElement;if(busy.value || feedback.value!==reviewClean.value && !window.confirm('Nhận xét chưa gửi sẽ được đóng. Chọn bản khác?')){target.value=selectedSubmissionId.value;return}selectedSubmissionId.value=target.value;feedback.value='';reviewClean.value='';reviewError.value=''}
function viewSubmission(id:string){if(feedback.value!==reviewClean.value && !window.confirm('Nhận xét chưa gửi sẽ được đóng. Tiếp tục?'))return;feedback.value='';reviewClean.value='';selectedSubmissionId.value=id;detailsOpen.value=true;void nextTick(()=>document.getElementById('mr-submission')?.scrollIntoView({block:'center',behavior:'smooth'}))}
const evaluationLink=(id:string)=>({path:'/evaluations',query:{projectId:projectId.value,milestoneId:milestoneId.value,submissionId:id}})
function beforeUnload(e:BeforeUnloadEvent){if(busy.value || dirty.value){e.preventDefault();e.returnValue=''}}
onBeforeRouteLeave(()=>canLeave())
onBeforeRouteUpdate(to=>!busy.value && (to.query.projectId===route.query.projectId && to.query.milestoneId===route.query.milestoneId || !dirty.value || window.confirm('Bạn có nội dung chưa lưu. Tiếp tục chuyển trang?')))
watch(()=>[route.query.projectId,route.query.milestoneId],()=>{const pid=typeof route.query.projectId==='string'?route.query.projectId:'';const mid=typeof route.query.milestoneId==='string'?route.query.milestoneId:'';if(pid && pid!==projectId.value && projects.value.some(p=>p.id===pid)){projectId.value=pid;milestoneId.value='';void loadMilestones()}else if(mid && mid!==milestoneId.value && milestones.value.some(m=>m.id===mid)){milestoneId.value=mid;void loadHistory()}})
watch(evaluating,value=>{if(value)detailsOpen.value=true})
watch(()=>route.query.submissionId,id=>{if(typeof id==='string' && submissions.value.some(s=>s.id===id))viewSubmission(id)})
onMounted(()=>{window.addEventListener('beforeunload',beforeUnload);void loadProjects()})
onUnmounted(()=>{disposed=true;sequence++;summaryAbort?.abort();window.removeEventListener('beforeunload',beforeUnload)})
</script>

<template>
<section class="milestone-results">
  <header class="mr-heading"><div><h2>{{heading}}</h2><p>{{evaluating?'Xem đúng bản nộp, ghi nhận xét và quyết định kết quả.':student?'Gửi kết quả Milestone và theo dõi phản hồi của giảng viên.':'Xem bản nộp và theo dõi kết quả theo từng Milestone.'}}</p></div><button class="mr-button" :disabled="loading || busy" @click="refresh"><AppIcon name="automation" :size="17" />{{loading?'Đang tải…':'Làm mới'}}</button></header>
  <p v-if="error" class="mr-notice red" role="alert">{{error}}</p><p v-if="success" class="mr-notice green" role="status">{{success}}</p>
  <article class="mr-card mr-context"><div class="mr-selectors"><div v-if="student && projects.length===1"><small>Đồ án của bạn</small><h3>{{project?.topicTitle}}</h3><p class="mr-muted">GV hướng dẫn: {{project?.lecturerName}}</p></div><label v-else>Đồ án<select :value="projectId" :disabled="loading || busy" aria-label="Chọn đồ án" @change="changeProject"><option v-if="!projects.length" value="">Chưa có đồ án</option><option v-for="p in projects" :key="p.id" :value="p.id">{{p.topicTitle}} · {{p.studentName}}</option></select></label><label>Milestone<select :value="milestoneId" :disabled="loading || busy" aria-label="Chọn Milestone" @change="changeMilestone"><option v-if="!milestones.length" value="">Chưa có Milestone</option><option v-for="m in milestones" :key="m.id" :value="m.id">{{m.title}}</option></select></label></div>
    <div v-if="project" class="mr-meta"><span>Sinh viên: <strong>{{project.studentName}}</strong></span><span>Hạn toàn đồ án: <strong>{{day(project.deadlineAt)}}</strong></span><span v-if="summary">Tiến độ toàn đồ án: <strong>{{summary.confirmedPercent==null?'Chưa xác nhận kế hoạch':percentText(summary.confirmedPercent)}}</strong></span><template v-if="milestone"><span>Milestone: <span class="mr-badge" :class="badge(milestone.status)">{{statusName(milestone.status)}}</span></span><span>Tiến độ Milestone: <strong>{{milestone.percentComplete}}%</strong></span></template></div>
    <details v-if="summary?.deadlineWarning" class="mr-risk" :class="summary.deadlineWarning.level"><summary>Tiến độ toàn đồ án {{summary.deadlineWarning.level==='danger'?'cần chú ý':'có cảnh báo'}} <span>Xem chi tiết</span></summary><p>{{summary.deadlineWarning.message}}</p></details><p v-if="summaryError" class="mr-muted" role="status">Chưa tải được tổng hợp tiến độ. {{summaryError}}</p>
  </article>
  <p v-if="loading" class="mr-notice" role="status">Đang tải bản nộp và lịch sử đánh giá…</p><article v-else-if="failed" class="mr-card mr-empty"><h3>Chưa tải đủ dữ liệu</h3><p>Hãy tải lại trước khi nộp hoặc đánh giá. Lỗi tải không có nghĩa là chưa có bản nộp.</p><button class="mr-button" @click="refresh">Thử lại</button></article>
  <article v-else-if="!milestone" class="mr-card mr-empty"><h3>{{project?'Đồ án chưa có Milestone':'Chưa có đồ án khả dụng'}}</h3><RouterLink v-if="project" class="mr-button" :to="{path:'/project-hub',query:{projectId:project.id,tab:'milestones'}}">Xem kế hoạch →</RouterLink></article>
  <template v-else>
    <article v-if="approved" class="mr-approval"><div><h3><span aria-hidden="true">✓</span> Milestone đã được phê duyệt</h3><p>Trạng thái hiện tại: Đã duyệt · Tiến độ Milestone {{milestone.percentComplete}}%.</p><p v-if="latestApproval"><strong>Phê duyệt bản nộp được ghi nhận:</strong> {{latestApproval.lecturerName || 'Chưa có tên người duyệt'}} · {{date(latestApproval.createdAt)}}<span v-if="latestApproval.submissionId"> · Bản nộp {{number(latestApproval.submissionId) || 'chưa tải được'}}</span><span v-else> · Chưa lưu liên kết bản nộp</span></p><p v-if="latestApproval?.feedback">Nhận xét: {{latestApproval.feedback}}</p><p v-else-if="criterionEvidence.length">Xem kết quả đầu việc hiện tại và các xác nhận được lưu bên dưới.</p><p v-else>Chưa có căn cứ phê duyệt chi tiết được lưu cho dữ liệu này.</p></div><RouterLink class="mr-button primary" :to="evidenceLink">Xem đầu việc và bằng chứng →</RouterLink></article>
    <p v-if="milestone.proposalStatus!=='CONFIRMED'" class="mr-notice amber">Kế hoạch Milestone chưa được xác nhận. <RouterLink :to="{path:'/project-hub',query:{projectId,milestoneId,tab:'milestones'}}">Xem kế hoạch →</RouterLink></p>
    <div v-if="student && !evaluating && !approved" class="mr-columns">
      <article class="mr-card"><div class="mr-card-heading"><h3>Chuẩn bị bản nộp mới</h3><span class="mr-badge blue">Lần nộp {{submissions.length+1}}</span></div><p class="mr-target"><strong>Kết quả cần đạt:</strong> {{milestone.expectedResult || 'Chưa cập nhật'}}</p>
        <form v-if="canSubmit || busy" class="mr-form" @submit.prevent="submit"><p v-if="formError" class="mr-notice red" role="alert">{{formError}}</p><label>Tóm tắt kết quả <span class="mr-required">*</span><textarea v-model="resultSummary" rows="4" maxlength="4000" :disabled="busy" required placeholder="Nêu kết quả đã làm và những nội dung đã sửa theo góp ý…" /></label><div class="mr-links-editor"><h4>Liên kết tài liệu / kết quả</h4><label v-if="legacyReference">Tham chiếu cũ (giữ nguyên hoặc xóa để thay bằng liên kết)<textarea v-model="legacyReference" rows="2" maxlength="1000" :disabled="busy" /></label><div v-for="(link,i) in links" :key="i" class="mr-link-row"><input v-model="link.label" :aria-label="`Tên liên kết ${i+1}`" maxlength="80" placeholder="GitHub, Demo, Tài liệu…" :disabled="busy" /><input v-model="link.url" :aria-label="`Địa chỉ liên kết ${i+1}`" type="url" placeholder="https://…" :disabled="busy" /><button type="button" class="mr-button remove" :aria-label="`Xóa liên kết ${i+1}`" :disabled="busy" @click="links.splice(i,1)">×</button></div><button type="button" class="mr-button compact" :disabled="busy || links.length>=5 || !!legacyReference" @click="addLink">+ Thêm liên kết</button><small>Tối đa 5 liên kết; tổng dữ liệu tài liệu tối đa 1000 ký tự.</small></div><div class="mr-form-actions"><button type="button" class="mr-button" :disabled="busy" @click="saveDraft">Lưu nháp</button><button v-if="saved" type="button" class="mr-button" :disabled="busy" @click="restoreDraft">Mở bản nháp</button><button type="submit" class="mr-button primary" :disabled="!canSubmit">{{busy?'Đang nộp…':milestone.status==='SUBMITTED'?'Nộp lại kết quả':'Nộp cho giảng viên'}}</button></div><p class="mr-muted">Nộp kết quả chưa tự xác nhận hoàn thành Milestone. Lưu nháp chỉ lưu trên tab trình duyệt này.</p></form><p v-else class="mr-muted">{{!active?'Đồ án không còn hoạt động.':'Hoàn tất xác nhận kế hoạch trước khi nộp kết quả.'}}</p>
      </article><aside><article class="mr-card"><h3>Phản hồi mới nhất</h3><template v-if="latestReview"><div class="mr-feedback-person"><strong>{{latestReview.lecturerName || 'Chưa có tên người nhận xét'}}</strong><small>{{date(latestReview.createdAt)}} · {{latestReview.submissionId?`Bản nộp ${number(latestReview.submissionId) || 'chưa tải được'}`:'Chưa lưu liên kết bản nộp'}}</small></div><span class="mr-badge" :class="latestReview.isApproved?'green':'amber'">{{latestReview.isApproved?'Đã phê duyệt':'Yêu cầu chỉnh sửa'}}</span><p class="mr-feedback">{{latestReview.feedback || 'Không có nhận xét bổ sung.'}}</p></template><p v-else class="mr-muted">Chưa có phản hồi được lưu.</p></article><article class="mr-card mr-tips"><h3>Trước khi nộp</h3><ul><li>Tóm tắt rõ kết quả và nội dung đã sửa.</li><li>Kiểm tra quyền xem các liên kết.</li><li>Đọc và xử lý góp ý của giảng viên.</li></ul></article></aside>
    </div>
    <div v-if="!student && !evaluating && !approved" class="mr-metrics"><article class="mr-card"><strong>{{submissions.length}}</strong><span>Bản nộp</span></article><article class="mr-card"><strong>{{submissions.filter(s=>submissionStatus(s.id)==='pending').length}}</strong><span>Chờ đánh giá</span></article><article class="mr-card"><strong>{{submissions.filter(s=>submissionStatus(s.id)==='revise').length}}</strong><span>Cần chỉnh sửa</span></article></div>
    <article v-if="!evaluating" class="mr-card"><div class="mr-card-heading"><h3>{{student?'Lịch sử bản nộp':'Bản nộp của sinh viên'}} ({{submissions.length}})</h3></div><div v-if="submissions.length" class="mr-filters"><label>Tìm kiếm<input v-model="query" type="search" placeholder="Tìm tóm tắt kết quả…" /></label><label>Trạng thái<select v-model="statusFilter" aria-label="Lọc trạng thái"><option value="">Tất cả trạng thái</option><option value="pending">Chờ đánh giá</option><option value="revise">Cần chỉnh sửa</option><option value="approved">Đã duyệt</option><option value="unlinked">Chưa gắn đánh giá</option></select></label></div><div v-if="submissions.length" class="mr-table-scroll"><table><thead><tr><th>Lần nộp</th><th>Ngày nộp</th><th>Tóm tắt kết quả</th><th>Tài liệu</th><th>Trạng thái</th><th>Thao tác</th></tr></thead><tbody><tr v-if="!rows.length"><td colspan="6">Không có bản nộp phù hợp bộ lọc.</td></tr><tr v-for="s in rows" :key="s.id"><td><strong>{{number(s.id)}}</strong><small v-if="s.id===latest?.id">Mới nhất</small></td><td>{{date(s.submittedAt)}}</td><td class="mr-table-summary">{{s.resultSummary}}</td><td>{{readResultLinks(s.documentReference).links.length?`${readResultLinks(s.documentReference).links.length} liên kết`:s.documentReference?'Tham chiếu':'—'}}</td><td><span class="mr-badge" :class="submissionStatus(s.id)==='approved'?'green':submissionStatus(s.id)==='revise'?'amber':'blue'">{{submissionLabel(s.id)}}</span></td><td><div class="mr-actions"><RouterLink v-if="lecturerRole && s.id===latest?.id && milestone.status==='SUBMITTED' && active && milestone.proposalStatus==='CONFIRMED'" class="mr-button compact primary" :to="evaluationLink(s.id)">Xem và đánh giá</RouterLink><button class="mr-button compact" :disabled="busy" @click="viewSubmission(s.id)">Xem chi tiết</button></div></td></tr></tbody></table></div><div v-else class="mr-empty"><AppIcon name="submissions" :size="36" /><h3>Chưa có bản nộp qua chức năng này.</h3><p v-if="approved">Bản nộp và các xác nhận đầu việc được theo dõi riêng. Xem căn cứ đã lưu bên dưới.</p></div><footer v-if="submissions.length" class="mr-pagination"><span>Hiển thị {{rows.length}} / {{filtered.length}} bản nộp</span><div>Trang {{page}} / {{pages}} <button class="mr-button compact" :disabled="page<=1" @click="page--">Trước</button><button class="mr-button compact" :disabled="page>=pages" @click="page++">Sau</button></div></footer></article>
    <div v-if="selected && detailsOpen || evaluating" class="mr-columns" :class="{'mr-student-detail':student && !evaluating}"><article id="mr-submission" class="mr-card"><div class="mr-card-heading"><h3>{{evaluating?'Bản nộp đang xem':'Chi tiết bản nộp'}}</h3></div><label v-if="submissions.length">Chọn bản nộp<select :value="selectedSubmissionId" :disabled="busy" aria-label="Chọn bản nộp" @change="selectSubmission"><option v-for="s in [...submissions].reverse()" :key="s.id" :value="s.id">Lần nộp {{number(s.id)}} · {{date(s.submittedAt)}}</option></select></label><template v-if="selected"><p class="mr-submission-summary">{{selected.resultSummary}}</p><div class="mr-document-links"><a v-for="(link,i) in readResultLinks(selected.documentReference).links" :key="i" class="mr-document" :href="safeResultUrl(link.url) || undefined" target="_blank" rel="noopener noreferrer"><AppIcon name="submissions" :size="20" /><span>{{link.label}}</span><span>↗</span></a></div><p v-if="readResultLinks(selected.documentReference).legacy" class="mr-legacy">{{readResultLinks(selected.documentReference).legacy}}</p><p class="mr-muted">{{submissionLabel(selected.id)}} · {{date(selected.submittedAt)}}</p><div v-if="linkedReview(selected.id)" class="mr-notice"><strong>Phản hồi cho bản nộp này</strong><p>{{linkedReview(selected.id)?.lecturerName || 'Chưa có tên người nhận xét'}} · {{date(linkedReview(selected.id)?.createdAt)}}</p><p>{{linkedReview(selected.id)?.feedback || 'Không có nhận xét bổ sung.'}}</p></div></template><p v-else class="mr-muted">Chưa có bản nộp để xem hoặc đánh giá.</p><RouterLink class="mr-button" :to="evidenceLink">Xem đầu việc và bằng chứng →</RouterLink><RouterLink v-if="!evaluating && lecturerRole && selected" class="mr-button" :to="evaluationLink(selected.id)">Mở trang đánh giá →</RouterLink></article>
      <article v-if="evaluating" class="mr-card"><h3>Phản hồi của giảng viên</h3><form v-if="canReview || busy" class="mr-form" @submit.prevent="review"><p v-if="reviewError" class="mr-notice red" role="alert">{{reviewError}}</p><label>Nhận xét / Nội dung cần chỉnh sửa<textarea v-model="feedback" rows="5" maxlength="4000" :disabled="busy" placeholder="Nêu nội dung đã kiểm tra và phần sinh viên cần bổ sung…" /></label><label class="mr-decision amber"><input v-model="decision" type="radio" value="revise" :disabled="busy" /><span><strong>Yêu cầu chỉnh sửa</strong><small>Cần ghi rõ nội dung yêu cầu sinh viên sửa.</small></span></label><label class="mr-decision green"><input v-model="decision" type="radio" value="approve" :disabled="busy" /><span><strong>Phê duyệt</strong><small>Milestone được tính 100% theo quy tắc hiện có; cần đủ xác nhận đầu việc nếu có.</small></span></label><p class="mr-muted">Đánh giá gắn với bản nộp {{selected?number(selected.id):'—'}}. Chỉ bản mới nhất đang chờ duyệt được đánh giá.</p><div class="mr-form-actions"><button type="button" class="mr-button" :disabled="busy" @click="feedback='';decision='revise';reviewError=''">Hủy</button><button type="submit" class="mr-button primary" :disabled="!canReview">{{busy?'Đang gửi…':'Gửi đánh giá'}}</button></div></form><p v-else class="mr-notice">{{!lecturerRole?'Tài khoản hiện tại chỉ xem kết quả.':approved?'Milestone đã được phê duyệt.':selected?.id!==latest?.id?'Bạn đang xem bản cũ. Chọn bản mới nhất để đánh giá.':!active?'Đồ án không còn hoạt động.':milestone.status!=='SUBMITTED'?'Chưa có bản nộp mới đang chờ đánh giá.':'Kế hoạch chưa được xác nhận.'}}</p><p class="mr-muted">Nhận xét trao đổi về đầu việc được lưu riêng tại Cập nhật tiến độ.</p><RouterLink :to="evidenceLink">Mở đầu việc để trao đổi →</RouterLink></article><article v-else-if="!student" class="mr-card"><h3>Phản hồi gần nhất</h3><template v-if="latestReview"><div class="mr-feedback-person"><strong>{{latestReview.lecturerName || 'Chưa có tên người nhận xét'}}</strong><small>{{date(latestReview.createdAt)}} · {{latestReview.submissionId?`Bản nộp ${number(latestReview.submissionId) || 'chưa tải được'}`:'Chưa lưu liên kết bản nộp'}}</small></div><p class="mr-feedback">{{latestReview.feedback || 'Không có nhận xét bổ sung.'}}</p></template><p v-else class="mr-muted">Chưa có đánh giá được lưu.</p></article>
    </div>
    <article v-if="approved" class="mr-card"><div class="mr-card-heading"><h3>Căn cứ và kết quả đầu việc hiện tại</h3><RouterLink class="mr-button compact" :to="evidenceLink">Xem bằng chứng →</RouterLink></div><p class="mr-target"><strong>Kết quả cần đạt:</strong> {{milestone.expectedResult || 'Chưa cập nhật'}}</p><div v-if="criterionEvidence.length" class="mr-evidence-list"><div v-for="c in criterionEvidence" :key="c.criterionId"><span class="mr-badge" :class="c.outcome==='full'?'green':'amber'">{{c.outcome==='full'?'Đạt':c.outcome==='partial'?'Một phần':'Chưa đủ'}}</span><div><strong>{{c.title}}</strong><p>{{c.source==='REVIEW'?'Xác nhận đầu việc':c.source==='AI'?'Bằng chứng AI':'Chưa có xác nhận'}}<span v-if="c.actorName"> · {{c.actorName}}</span><span v-if="c.recordedAt"> · {{date(c.recordedAt)}}</span></p><p v-if="c.note">{{c.note}}</p></div></div></div><p v-else class="mr-muted">Chưa có đầu việc được lưu trong phần này. Không suy đoán người duyệt hoặc thời điểm xác nhận từ trạng thái hiện tại.</p></article>
    <article v-if="evaluating || approved && reviews.length" class="mr-card"><h3>Lịch sử đánh giá ({{reviews.length}})</h3><div v-if="reviews.length" class="mr-table-scroll"><table><thead><tr><th>Ngày đánh giá</th><th>Bản nộp</th><th>Người đánh giá</th><th>Kết quả</th><th>Nhận xét</th></tr></thead><tbody><tr v-for="r in [...reviews].reverse()" :key="r.id"><td>{{date(r.createdAt)}}</td><td>{{r.submissionId?`Bản ${number(r.submissionId) || 'chưa tải được'}`:'Chưa lưu liên kết bản nộp'}}</td><td>{{r.lecturerName || 'Chưa có dữ liệu'}}</td><td><span class="mr-badge" :class="r.isApproved?'green':'amber'">{{r.isApproved?'Phê duyệt':'Yêu cầu chỉnh sửa'}}</span></td><td class="mr-table-summary">{{r.feedback || 'Không có nhận xét bổ sung.'}}</td></tr></tbody></table></div><p v-else class="mr-muted">Chưa có đánh giá được lưu.</p></article>
  </template>
</section>
</template>
