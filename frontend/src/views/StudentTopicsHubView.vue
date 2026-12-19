<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, reactive, ref, watch } from 'vue'
import { onBeforeRouteLeave, onBeforeRouteUpdate, useRoute, useRouter } from 'vue-router'
import AppIcon from '../components/AppIcon.vue'
import { useAuthStore } from '../stores/auth'
import { HttpError } from '../api/client'
import { topicsApi } from '../features/topics/topics.api'
import { periodsApi } from '../features/periods/periods.api'
import { topicregistrationsApi } from '../features/topicregistrations/topicregistrations.api'
import { globalCapacityApi } from '../features/capacity/globalCapacity.api'
import { supervisionApi, type JointTopicDraft, type LecturerCapacityV06, type LecturerRequestV06, type ProjectV06 } from '../features/supervision/supervision.api'
import type { Topic, TopicRegistration, RegistrationPeriod } from '../features/topics/topics.types'
import '../styles/studentTopics.css'

const auth=useAuthStore(), route=useRoute(), router=useRouter()
// Retain existing query IDs so old bookmarks, notifications and other modules still work.
const tabs=[{id:'topics',label:'Danh sách đề tài'},{id:'requests',label:'Đăng ký hướng dẫn'},{id:'registrations',label:'Lịch sử đăng ký'}] as const
type Tab=typeof tabs[number]['id']
const active=computed<Tab>(()=>typeof route.query.revisionId==='string' ? 'requests' : typeof route.query.requestId==='string' ? 'registrations' : tabs.find(t=>t.id===route.query.tab)?.id || 'topics')
const buttons=ref<HTMLButtonElement[]>([])
const projects=ref<ProjectV06[]>([]), requests=ref<LecturerRequestV06[]>([]), legacy=ref<TopicRegistration[]>([]), mine=ref<Topic[]>([])
const catalog=ref<Topic[]>([]), periods=ref<RegistrationPeriod[]>([]), capacities=ref<LecturerCapacityV06[]>([])
const loading=ref(true), busy=ref(false), failures=ref<string[]>([]), error=ref(''), success=ref(''), projectId=ref('')
let disposed=false, sequence=0
const activeProjects=computed(()=>projects.value.filter(p=>p.studentUserId===auth.currentUser?.userId && p.status!=='CANCELLED'))
const official=computed(()=>activeProjects.value.find(p=>p.id===projectId.value) || activeProjects.value[0])
const locked=computed(()=>!!official.value || requests.value.some(r=>r.status==='ACCEPTED') || mine.value.length>0 || legacy.value.some(r=>r.status==='ACCEPTED'))
const ready=computed(()=>!loading.value && !busy.value && failures.value.length===0)
const currentPeriod=computed(()=>periods.value.filter(p=>p.isOpen && Date.parse(p.startsAt)<=Date.now() && Date.parse(p.endsAt)>Date.now()).sort((a,b)=>Date.parse(b.startsAt)-Date.parse(a.startsAt))[0])
const normalize=(s:string)=>s.normalize('NFD').replace(/[\u0300-\u036f]/g,'').replace(/đ/g,'d').replace(/Đ/g,'D').toLowerCase().trim()
const date=(s:string)=>Number.isFinite(Date.parse(s))?new Intl.DateTimeFormat('vi-VN',{timeZone:'Asia/Ho_Chi_Minh',dateStyle:'short'}).format(new Date(s)):'Chưa có dữ liệu'
const title=(r:LecturerRequestV06)=>r.isCombined ? r.draftTitle || r.topicTitle : r.topicTitle
const status=(s:string)=>({PENDING:'Chờ phản hồi',PENDING_APPROVAL:'Chờ duyệt',REVISION_REQUIRED:'Cần chỉnh sửa',OFFERED:'Giảng viên đã đồng ý',ACCEPTED:'Đã xác nhận',REJECTED:'Từ chối',CANCELLED:'Đã hủy',APPROVED:'Đã duyệt',PUBLISHED:'Đã công bố',DRAFT:'Bản nháp',IN_PROGRESS:'Đang thực hiện',COMPLETED:'Đã hoàn thành',REGISTERED:'Đã đăng ký'}[s] || 'Chưa xác định')
const tone=(s:string)=>['ACCEPTED','APPROVED','PUBLISHED','COMPLETED'].includes(s)?'green':['PENDING','REVISION_REQUIRED','PENDING_APPROVAL'].includes(s)?'amber':s==='REJECTED'?'red':s==='OFFERED'?'blue':'gray'
function message(e:unknown){return e instanceof HttpError?e.payload?.message || `Không thể thực hiện yêu cầu (${e.status}).`:e instanceof Error?e.message:'Chưa tải được dữ liệu.'}
async function allTopics(){
  const items:Topic[]=[];let page=1
  for(;;){
    const result=await topicsApi.list('',page,100)
    if(disposed)return []
    items.push(...result.items)
    if(items.length>=result.total)return items
    if(!result.items.length)throw new Error('Danh sách đề tài trả thiếu dữ liệu. Hãy tải lại.')
    page++
  }
}
async function load(){
  if(busy.value)return
  const seq=++sequence;loading.value=true;error.value=''
  const result=await Promise.allSettled([supervisionApi.projects(),supervisionApi.requests(),topicregistrationsApi.list(),topicsApi.mine(),allTopics(),periodsApi.list(),globalCapacityApi.list()])
  if(disposed || seq!==sequence)return
  const names=['Đồ án','Yêu cầu hướng dẫn','Đăng ký cũ','Đề tài của tôi','Danh sách đề tài','Đợt đăng ký','Sức chứa giảng viên']
  failures.value=result.flatMap((r,i)=>r.status==='rejected'?[`${names[i]}: ${message(r.reason)}`]:[])
  if(result[0].status==='fulfilled')projects.value=result[0].value
  if(result[1].status==='fulfilled')requests.value=result[1].value.filter(r=>r.studentUserId===auth.currentUser?.userId)
  if(result[2].status==='fulfilled')legacy.value=result[2].value.filter(r=>r.studentUserId===auth.currentUser?.userId)
  if(result[3].status==='fulfilled')mine.value=result[3].value
  if(result[4].status==='fulfilled')catalog.value=result[4].value
  if(result[5].status==='fulfilled')periods.value=result[5].value
  if(result[6].status==='fulfilled')capacities.value=result[6].value
  loading.value=false
}
async function refresh(){success.value='';await load()}
const search=ref(''), availability=ref('all'), author=ref(''), catalogPage=ref(1), pageSize=8
const authors=computed(()=>Array.from(new Set(catalog.value.map(t=>t.proposedBy))).sort((a,b)=>a.localeCompare(b,'vi')))
const isMine=(t:Topic)=>t.reservedForStudentUserId===auth.currentUser?.userId || mine.value.some(m=>m.id===t.id)
const isAvailable=(t:Topic)=>['APPROVED','PUBLISHED'].includes(t.status) && t.isRegistrationOpen && !t.reservedForStudentUserId
const filteredTopics=computed(()=>catalog.value.filter(t=>(!search.value || normalize(`${t.title} ${t.description} ${t.proposedBy}`).includes(normalize(search.value))) && (!author.value || t.proposedBy===author.value) && (availability.value==='all' || (availability.value==='mine'?isMine(t):isAvailable(t)))))
const catalogPages=computed(()=>Math.max(1,Math.ceil(filteredTopics.value.length/pageSize)))
const pageTopics=computed(()=>filteredTopics.value.slice((catalogPage.value-1)*pageSize,catalogPage.value*pageSize))
watch([search,availability,author],()=>catalogPage.value=1)
watch(catalogPages,n=>catalogPage.value=Math.min(catalogPage.value,n))
const selectable=computed(()=>catalog.value.filter(isAvailable))
const reusable=computed(()=>requests.value.filter(r=>{
  const topic=catalog.value.find(t=>t.id===r.topicId)
  return r.isCombined && ['PENDING','OFFERED','REVISION_REQUIRED'].includes(r.status) &&
    !selectable.value.some(t=>t.id===r.topicId) && !mine.value.some(t=>t.id===r.topicId) &&
    (!topic || topic.proposedByUserId===auth.currentUser?.userId && topic.status==='PENDING_APPROVAL')
}).filter((r,i,rows)=>rows.findIndex(x=>x.topicId===r.topicId)===i))

// Drafts stay on this browser tab, scoped to the signed-in student; nothing is sent by Save draft.
const blank=():JointTopicDraft=>({title:'',description:'',objective:'',expectedContent:'',proposedTechnology:''})
const draft=reactive<JointTopicDraft>(blank()), topicId=ref('new'), lecturerId=ref(''), step=ref(1), revisionId=ref('')
const fields=[{key:'title',label:'Tên đề tài',max:300},{key:'description',label:'Mô tả',max:4000},{key:'objective',label:'Mục tiêu',max:2000},{key:'expectedContent',label:'Nội dung dự kiến',max:2000},{key:'proposedTechnology',label:'Công nghệ dự kiến',max:1000}] as const
const fieldErrors=ref<Partial<Record<keyof JointTopicDraft,string>>>({})
const source=computed(()=>catalog.value.find(t=>t.id===topicId.value))
const fixedLecturer=computed(()=>source.value?.proposedByRole==='Lecturer'?source.value.proposedByUserId:'')
const lecturer=computed(()=>capacities.value.find(c=>c.lecturerUserId===lecturerId.value))
const revision=computed(()=>requests.value.find(r=>r.id===revisionId.value && r.isCombined && r.status==='REVISION_REQUIRED'))
const draftKey=`studentprojects.topic-draft.v1.${auth.currentUser?.userId}`
const savedDraft=ref(false)
const snapshot=()=>JSON.stringify({topicId:topicId.value,lecturerId:lecturerId.value,draft:{...draft}})
const cleanSnapshot=ref(snapshot())
const dirty=computed(()=>snapshot()!==cleanSnapshot.value)
function saveDraft(){
  try{sessionStorage.setItem(draftKey,JSON.stringify({version:1,topicId:topicId.value,lecturerId:lecturerId.value,draft:{...draft}}));savedDraft.value=true;cleanSnapshot.value=snapshot();success.value='Đã lưu bản nháp trên tab trình duyệt này. Chưa gửi đến giảng viên.'}
  catch{error.value='Trình duyệt không cho lưu bản nháp. Hãy giữ trang này mở.'}
}
function restoreDraft(){
  if(!ready.value || locked.value || revisionId.value)return
  try{
    const data=JSON.parse(sessionStorage.getItem(draftKey)||'null')
    if(!data || data.version!==1 || !data.draft || fields.some(f=>typeof data.draft[f.key]!=='string' || data.draft[f.key].length>f.max))throw new Error()
    if(!canReplaceDraft())return
    topicId.value=typeof data.topicId==='string'?data.topicId:'new';lecturerId.value=typeof data.lecturerId==='string'?data.lecturerId:''
    Object.assign(draft,data.draft);step.value=1;cleanSnapshot.value=snapshot();fieldErrors.value={};success.value='Đã mở bản nháp. Kiểm tra lại đề tài, giảng viên và số suất trước khi gửi.'
  }catch{error.value='Không thể mở bản nháp đã lưu. Bạn có thể nhập lại hoặc lưu bản mới.'}
}
function canReplaceDraft(){return !busy.value && (!dirty.value || window.confirm('Nội dung chưa lưu sẽ được thay thế. Tiếp tục?'))}
function pickTopic(id:string,check=true){
  if(check && !canReplaceDraft())return
  topicId.value=id;lecturerId.value='';step.value=1;fieldErrors.value={}
  const t=selectable.value.find(t=>t.id===id), r=reusable.value.find(r=>r.topicId===id)
  Object.assign(draft,t?{title:t.title,description:t.description,objective:t.objective||'',expectedContent:t.expectedContent||'',proposedTechnology:t.proposedTechnology||''}:r?{title:title(r),description:r.draftDescription||'',objective:r.draftObjective||'',expectedContent:r.draftExpectedContent||'',proposedTechnology:r.draftProposedTechnology||''}:blank())
  if(fixedLecturer.value)lecturerId.value=fixedLecturer.value
  cleanSnapshot.value=snapshot()
}
function changeTopic(event:Event){const target=event.target as HTMLSelectElement;pickTopic(target.value);target.value=topicId.value}
function chooseExisting(){if(topicId.value!=='new')return;const id=selectable.value[0]?.id || reusable.value[0]?.topicId;if(id)pickTopic(id)}
function validDraft(){
  const errors:Partial<Record<keyof JointTopicDraft,string>>={}
  for(const f of fields)if(!draft[f.key].trim())errors[f.key]=`Vui lòng nhập ${f.label.toLowerCase()}.`;else if(draft[f.key].trim().length>f.max)errors[f.key]=`Tối đa ${f.max} ký tự.`
  fieldErrors.value=errors
  if(Object.keys(errors).length){void nextTick(()=>document.querySelector<HTMLElement>('.student-topics [aria-invalid="true"]')?.focus());return false}
  return true
}
function validLecturer(){
  if(!currentPeriod.value && !revisionId.value){error.value='Chưa có đợt đăng ký đang mở. Vui lòng chờ đợt tiếp theo.';return false}
  if(!lecturer.value || lecturer.value.remaining<=0 || (fixedLecturer.value && lecturerId.value!==fixedLecturer.value)){error.value='Vui lòng chọn giảng viên còn suất phù hợp với đề tài.';return false}
  if(topicId.value!=='new' && !selectable.value.some(t=>t.id===topicId.value) && !reusable.value.some(r=>r.topicId===topicId.value)){error.value='Đề tài không còn khả dụng. Hãy chọn lại.';return false}
  if(requests.value.some(r=>r.topicId===topicId.value && r.lecturerUserId===lecturerId.value && ['PENDING','OFFERED','REVISION_REQUIRED'].includes(r.status))){error.value='Bạn đã có yêu cầu đang xử lý cho đề tài và giảng viên này. Hãy xem Lịch sử đăng ký.';return false}
  return true
}
function next(){error.value='';if(!ready.value || locked.value)return;if(step.value===1 && validDraft())step.value=2;else if(step.value===2 && validLecturer())step.value=3}
async function submit(){
  if(!ready.value || locked.value || !validDraft())return
  if(revisionId.value){if(!revision.value){error.value='Yêu cầu không còn cần chỉnh sửa. Hãy tải lại.';return}}
  else if(step.value!==3 || !validLecturer())return
  busy.value=true;error.value='';success.value=''
  const edited=!!revisionId.value
  try{
    const body=Object.fromEntries(fields.map(f=>[f.key,draft[f.key].trim()])) as JointTopicDraft
    if(edited)await supervisionApi.resubmit(revisionId.value,body)
    else await supervisionApi.combined({topicId:topicId.value==='new'?null:topicId.value,lecturerUserId:lecturerId.value,registrationPeriodId:currentPeriod.value!.id,draft:body})
    if(disposed)return
    // Clear only after the API succeeds. A conflict/error leaves the user's input intact.
    if(!edited){try{sessionStorage.removeItem(draftKey)}catch{}savedDraft.value=false}
    Object.assign(draft,blank());topicId.value='new';lecturerId.value='';revisionId.value='';step.value=1;cleanSnapshot.value=snapshot()
    busy.value=false
    await router.replace({path:'/topic-hub',query:{tab:'registrations'}})
    await load();success.value=edited?'Đã gửi lại bản chỉnh sửa cho giảng viên.':'Đã gửi yêu cầu hướng dẫn. Theo dõi phản hồi trong lịch sử đăng ký.'
  }catch(e){
    const text=message(e);busy.value=false
    if(e instanceof HttpError && [404,409].includes(e.status))await load()
    error.value=text
  }finally{busy.value=false}
}
function startRevision(r:LecturerRequestV06){
  if(!ready.value || locked.value || !canReplaceDraft() || !r.isCombined || r.status!=='REVISION_REQUIRED')return
  revisionId.value=r.id;topicId.value=r.topicId;lecturerId.value=r.lecturerUserId
  Object.assign(draft,{title:title(r),description:r.draftDescription||'',objective:r.draftObjective||'',expectedContent:r.draftExpectedContent||'',proposedTechnology:r.draftProposedTechnology||''})
  cleanSnapshot.value=snapshot();fieldErrors.value={};step.value=1
  void router.push({path:'/topic-hub',query:{tab:'requests',revisionId:r.id}})
}
async function selectTab(tab:Tab){
  if(busy.value)return
  if(revisionId.value && tab!=='requests'){
    if(!canReplaceDraft())return
    revisionId.value='';Object.assign(draft,blank());topicId.value='new';lecturerId.value='';cleanSnapshot.value=snapshot()
  }
  await router.push({path:'/topic-hub',query:{tab}})
}
function tabKey(e:KeyboardEvent,i:number){const last=tabs.length-1;const n=e.key==='Home'?0:e.key==='End'?last:e.key==='ArrowRight'?(i+1)%tabs.length:e.key==='ArrowLeft'?(i+last)%tabs.length:-1;if(n>=0){e.preventDefault();buttons.value[n]?.focus();void selectTab(tabs[n]!.id)}}
async function applyLink(){
  if(!ready.value)return
  const requestId=typeof route.query.requestId==='string'?route.query.requestId:''
  const index=requestId?history.value.findIndex(r=>r.request?.id===requestId):-1
  if(index>=0){historyQuery.value='';historyStatus.value='';historyKind.value='';await nextTick();historyPage.value=Math.floor(index/pageSize)+1;await nextTick();document.getElementById(`request-${requestId}`)?.scrollIntoView({block:'center'})}
  const rid=typeof route.query.revisionId==='string'?route.query.revisionId:''
  if(!rid && revisionId.value){revisionId.value='';Object.assign(draft,blank());topicId.value='new';lecturerId.value='';cleanSnapshot.value=snapshot();fieldErrors.value={}}
  if(rid && rid!==revisionId.value){const r=requests.value.find(r=>r.id===rid);if(r && r.isCombined && r.status==='REVISION_REQUIRED' && !locked.value)startRevision(r);else error.value='Yêu cầu chỉnh sửa này không còn khả dụng. Hãy kiểm tra lịch sử đăng ký.';return}
  if(rid || locked.value || active.value!=='requests')return
  const tid=typeof route.query.topicId==='string'?route.query.topicId:''
  if(tid && tid!==topicId.value){
    try{if(!catalog.value.some(t=>t.id===tid))catalog.value.push(await topicsApi.get(tid));const t=catalog.value.find(t=>t.id===tid);if(!t || !isAvailable(t)){error.value='Đề tài đã đóng hoặc đã có sinh viên.';return}pickTopic(tid)}catch(e){error.value=message(e)}
  }
  const lid=typeof route.query.lecturerId==='string'?route.query.lecturerId:''
  if(lid){const c=capacities.value.find(c=>c.lecturerUserId===lid);if(c && c.remaining>0 && (!fixedLecturer.value || lid===fixedLecturer.value))lecturerId.value=lid;else error.value='Giảng viên trong liên kết hiện không còn suất hoặc không phù hợp với đề tài.'}
}
watch(()=>[route.query.topicId,route.query.lecturerId,route.query.revisionId,route.query.requestId,route.query.tab],()=>void applyLink())

// Every source record keeps its own identity, even when topic/title/lecturer coincide.
interface HistoryRow { key:string; kind:'joint'|'supervision'|'legacy'; id:string; title:string; lecturer:string; period:string; status:string; createdAt:string; reason:string|null; request?:LecturerRequestV06; registration?:TopicRegistration }
const history=computed<HistoryRow[]>(()=>[
  ...requests.value.map(r=>({key:`request:${r.id}`,kind:r.isCombined?'joint' as const:'supervision' as const,id:r.id,title:title(r),lecturer:r.lecturerName,period:r.periodName,status:r.status,createdAt:r.createdAt,reason:r.rejectionReason,request:r})),
  ...legacy.value.map(r=>({key:`legacy:${r.id}`,kind:'legacy' as const,id:r.id,title:r.topicTitle,lecturer:'—',period:r.periodName,status:r.status,createdAt:r.createdAt,reason:null,registration:r}))
].sort((a,b)=>(Date.parse(b.createdAt)||0)-(Date.parse(a.createdAt)||0)||a.key.localeCompare(b.key)))
const historyQuery=ref(''), historyStatus=ref(''), historyKind=ref(''), historyPage=ref(1)
const historyStates=computed(()=>Array.from(new Set(history.value.map(r=>r.status))))
const kindName=(kind:string)=>kind==='joint'?'Đề tài + hướng dẫn':kind==='legacy'?'Đăng ký đề tài cũ':'Yêu cầu hướng dẫn'
const filteredHistory=computed(()=>history.value.filter(r=>(!historyStatus.value || r.status===historyStatus.value) && (!historyKind.value || r.kind===historyKind.value) && normalize(`${r.title} ${r.lecturer} ${r.period} ${r.reason||''}`).includes(normalize(historyQuery.value))))
const historyPages=computed(()=>Math.max(1,Math.ceil(filteredHistory.value.length/pageSize)))
const pageHistory=computed(()=>filteredHistory.value.slice((historyPage.value-1)*pageSize,historyPage.value*pageSize))
watch([historyQuery,historyStatus,historyKind],()=>historyPage.value=1)
watch(historyPages,n=>historyPage.value=Math.min(historyPage.value,n))
const projectFor=(r:HistoryRow)=>r.kind!=='legacy' && r.status==='ACCEPTED'?activeProjects.value.find(p=>p.acceptedLecturerRequestId===r.id && p.studentUserId===r.request?.studentUserId && p.lecturerUserId===r.request?.lecturerUserId):undefined
const dialog=ref<HTMLDialogElement>(), modalTopic=ref<Topic>(), modalHistory=ref<HistoryRow>()
async function showTopic(t:Topic){modalHistory.value=undefined;modalTopic.value=t;await nextTick();dialog.value?.showModal()}
async function showHistory(r:HistoryRow){modalTopic.value=undefined;modalHistory.value=r;await nextTick();dialog.value?.showModal()}
function close(){dialog.value?.close();modalTopic.value=undefined;modalHistory.value=undefined}
async function registerTopic(t:Topic){if(!ready.value || locked.value)return;close();if(!canReplaceDraft())return;pickTopic(t.id,false);await router.push({path:'/topic-hub',query:{tab:'requests'}})}
async function cancelLegacy(r:TopicRegistration){
  if(!ready.value || r.status!=='PENDING' || !window.confirm('Hủy yêu cầu đăng ký đề tài đang chờ này? Lịch sử vẫn được giữ lại.'))return
  busy.value=true;error.value=''
  try{await topicregistrationsApi.cancel(r.id);busy.value=false;close();await load();success.value='Đã hủy yêu cầu đăng ký đề tài.'}catch(e){const text=message(e);busy.value=false;if(e instanceof HttpError && [404,409].includes(e.status)){close();await load()}error.value=text}finally{busy.value=false}
}
function beforeUnload(e:BeforeUnloadEvent){if(busy.value || dirty.value){e.preventDefault();e.returnValue=''}}
onBeforeRouteUpdate(to=>!busy.value && (!revisionId.value || to.query.revisionId===revisionId.value || !dirty.value || window.confirm('Bản chỉnh sửa chưa gửi sẽ được đóng. Tiếp tục?')))
onBeforeRouteLeave(()=>!busy.value && (!dirty.value || window.confirm('Bạn có nội dung chưa lưu. Rời trang?')))
onMounted(async()=>{try{savedDraft.value=!!sessionStorage.getItem(draftKey)}catch{}window.addEventListener('beforeunload',beforeUnload);await load();await applyLink()})
onUnmounted(()=>{disposed=true;sequence++;window.removeEventListener('beforeunload',beforeUnload);dialog.value?.close()})
</script>

<template>
<section class="student-topics">
  <header class="st-heading"><div><h2>Đề tài và đăng ký</h2><p>Khám phá đề tài, đăng ký hướng dẫn và theo dõi phản hồi.</p></div><button class="st-button" :disabled="loading || busy" @click="refresh"><AppIcon name="automation" :size="17" />{{loading?'Đang tải…':'Làm mới'}}</button></header>
  <p v-if="error" class="st-notice red" role="alert">{{error}}</p>
  <p v-if="success" class="st-notice green" role="status">{{success}}</p>
  <div v-if="failures.length" class="st-notice red" role="alert"><strong>Chưa tải đủ dữ liệu để xác định trạng thái đăng ký.</strong><p v-for="f in failures" :key="f">{{f}}</p><button class="st-button" :disabled="loading || busy" @click="refresh">Thử lại</button></div>
  <p v-if="loading" class="st-notice" role="status">Đang tải đề tài và kiểm tra thông tin hướng dẫn…</p>
  <article v-if="official" class="st-official st-card"><span class="st-avatar"><AppIcon name="lecturerconfirmation" :size="28" /></span><div class="st-official-copy"><small>Đề tài của tôi</small><h3>{{official.topicTitle}}</h3><p>GV hướng dẫn: <strong>{{official.lecturerName}}</strong></p><label v-if="activeProjects.length>1">Đồ án<select v-model="projectId" :disabled="busy"><option v-for="p in activeProjects" :key="p.id" :value="p.id">{{p.topicTitle}} · {{p.lecturerName}}</option></select></label></div><span class="st-badge green">{{status(official.status)}}</span><RouterLink class="st-button primary" :to="{path:'/project-hub',query:{projectId:official.id,tab:'projects'}}">Mở đồ án →</RouterLink></article>
  <nav class="st-tabs" role="tablist" aria-label="Đề tài và đăng ký"><button v-for="(t,i) in tabs" :id="`st-tab-${t.id}`" :key="t.id" ref="buttons" role="tab" :aria-selected="active===t.id" :aria-controls="`st-panel-${t.id}`" :tabindex="active===t.id?0:-1" :disabled="busy" @click="selectTab(t.id)" @keydown="tabKey($event,i)"><span>{{i+1}}</span>{{t.label}}</button></nav>
  <div :id="`st-panel-${active}`" role="tabpanel" :aria-labelledby="`st-tab-${active}`">
    <template v-if="active==='topics'">
      <article class="st-card"><div class="st-card-heading"><h3>Khám phá đề tài <small>({{catalog.length}})</small></h3><button v-if="ready && !locked" class="st-button primary" @click="selectTab('requests')">+ Tự đề xuất đề tài</button></div>
        <div class="st-filters"><label class="grow">Tìm kiếm<input v-model="search" type="search" placeholder="Tìm tên đề tài hoặc người đề xuất…" /></label><label>Người đề xuất<select v-model="author" aria-label="Người đề xuất"><option value="">Tất cả người đề xuất</option><option v-for="name in authors" :key="name">{{name}}</option></select></label><div class="st-segments" role="group" aria-label="Lọc đăng ký"><button v-for="f in [{id:'all',label:'Tất cả'},{id:'available',label:'Còn đăng ký'},{id:'mine',label:'Đề tài của tôi'}]" :key="f.id" class="st-button" :aria-pressed="availability===f.id" @click="availability=f.id">{{f.label}}</button></div></div>
        <div class="st-table-scroll"><table><thead><tr><th>Đề tài</th><th>Người đề xuất</th><th>Trạng thái</th><th>Đăng ký</th><th>Thao tác</th></tr></thead><tbody><tr v-if="!pageTopics.length"><td colspan="5" class="st-empty">{{loading?'Đang tải…':failures.length?'Danh sách có thể chưa đầy đủ. Hãy tải lại.':'Không có đề tài phù hợp.'}}</td></tr><tr v-for="t in pageTopics" :key="t.id"><td class="st-title"><strong>{{t.title}}</strong><p class="st-clamp">{{t.description}}</p></td><td>{{t.proposedBy}}</td><td><span class="st-badge" :class="tone(t.status)">{{status(t.status)}}</span></td><td><span class="st-badge" :class="isMine(t)?'blue':isAvailable(t)?'green':'gray'">{{isMine(t)?'Đề tài của tôi':t.reservedForStudentUserId?'Đã có sinh viên':isAvailable(t)?'Còn đăng ký':'Đã đóng'}}</span></td><td><button class="st-button compact" @click="showTopic(t)">Xem chi tiết ›</button></td></tr></tbody></table></div>
        <footer class="st-pagination"><span>Hiển thị {{pageTopics.length}} / {{filteredTopics.length}} đề tài</span><div><span>Trang {{catalogPage}} / {{catalogPages}}</span><button class="st-button" :disabled="catalogPage<=1" @click="catalogPage--">Trước</button><button class="st-button" :disabled="catalogPage>=catalogPages" @click="catalogPage++">Sau</button></div></footer>
      </article><p v-if="official" class="st-notice blue">Bạn đã có giảng viên hướng dẫn chính thức. Bạn vẫn có thể xem thông tin các đề tài khác.</p>
    </template>
    <template v-else-if="active==='requests'">
      <article v-if="locked" class="st-card st-empty"><AppIcon name="lecturerconfirmation" :size="36" /><h3>{{official?'Bạn đã có giảng viên hướng dẫn':'Bạn đã có đề tài hoặc yêu cầu được xác nhận'}}</h3><p>{{official?'Tiếp tục thực hiện đồ án và theo dõi kế hoạch của bạn.':'Hãy kiểm tra thông tin đã xác nhận trong lịch sử trước khi đăng ký khác.'}}</p><div class="st-actions"><RouterLink v-if="official" class="st-button primary" :to="{path:'/project-hub',query:{projectId:official.id,tab:'projects'}}">Mở đồ án →</RouterLink><button class="st-button" @click="selectTab('registrations')">Xem lịch sử đăng ký</button><RouterLink class="st-button" to="/lecturer-confirmation">Thông tin hướng dẫn</RouterLink></div></article>
      <template v-else-if="!loading && !failures.length">
        <p v-if="!currentPeriod && !revisionId" class="st-notice amber">Chưa có đợt đăng ký đang mở. Bạn có thể chuẩn bị bản nháp; chỉ gửi được khi có đợt đang mở.</p>
        <p v-if="requests.some(r=>r.status==='OFFERED') && !revisionId" class="st-notice blue">Bạn đã có giảng viên đồng ý hướng dẫn. <RouterLink to="/lecturer-confirmation">Xem và xác nhận giảng viên →</RouterLink></p>
        <ol v-if="!revisionId" class="st-steps" aria-label="Các bước đăng ký"><li v-for="(label,i) in ['Nội dung đề tài','Chọn giảng viên','Kiểm tra và gửi']" :key="label" :aria-current="step===i+1?'step':undefined" :class="{done:step>i+1,active:step===i+1}"><b>{{step>i+1?'✓':i+1}}</b>{{label}}</li></ol>
        <div class="st-registration-layout"><article class="st-card"><div class="st-card-heading"><h3>{{revisionId?'Chỉnh sửa theo góp ý':'Đăng ký hướng dẫn'}}</h3><span class="st-badge blue">{{revisionId?'Bản chỉnh sửa':'Bản nháp'}}</span></div>
          <p v-if="revisionId" class="st-notice amber"><strong>{{revision?.lecturerName || 'Giảng viên'}} yêu cầu chỉnh sửa:</strong> {{revision?.rejectionReason || 'Xem lại nội dung đề xuất.'}}</p>
          <form class="st-form" @submit.prevent="revisionId || step===3?submit():next()">
            <template v-if="step===1 || revisionId">
              <template v-if="!revisionId"><div class="st-segments"><button type="button" class="st-button" :aria-pressed="topicId==='new'" :disabled="busy" @click="pickTopic('new')">Tự đề xuất</button><button type="button" class="st-button" :aria-pressed="topicId!=='new'" :disabled="busy || (!selectable.length && !reusable.length)" @click="chooseExisting">Chọn đề tài có sẵn</button></div>
                <label>Đề tài<select :value="topicId" :disabled="busy" @change="changeTopic($event)"><option value="new">Tự đề xuất đề tài mới</option><option v-for="t in selectable" :key="t.id" :value="t.id">{{t.title}} · {{t.proposedBy}}</option><optgroup v-if="reusable.length" label="Đề xuất đã gửi — gửi thêm giảng viên"><option v-for="r in reusable" :key="r.topicId" :value="r.topicId">{{title(r)}}</option></optgroup></select></label>
                <p v-if="source" class="st-hint">Nội dung dưới đây là bản đề xuất riêng của bạn. Đề tài gốc không bị thay đổi.</p></template>
              <div class="st-field-grid"><label v-for="f in fields" :key="f.key" :class="{wide:['title','description','proposedTechnology'].includes(f.key)}">{{f.label}} <span class="st-required">*</span><input v-if="f.key==='title' || f.key==='proposedTechnology'" :id="`st-${f.key}`" v-model="draft[f.key]" :maxlength="f.max" :disabled="busy" :aria-invalid="!!fieldErrors[f.key]" :aria-describedby="fieldErrors[f.key]?`st-error-${f.key}`:undefined" /><textarea v-else :id="`st-${f.key}`" v-model="draft[f.key]" :maxlength="f.max" :disabled="busy" :aria-invalid="!!fieldErrors[f.key]" :aria-describedby="fieldErrors[f.key]?`st-error-${f.key}`:undefined" rows="3" /><small v-if="fieldErrors[f.key]" :id="`st-error-${f.key}`" class="st-field-error">{{fieldErrors[f.key]}}</small></label></div>
            </template>
            <template v-else-if="step===2">
              <h4>Chọn giảng viên hướng dẫn</h4><p class="st-hint">{{fixedLecturer?'Đề tài do giảng viên tạo chỉ đăng ký với chính giảng viên đó.':'Bạn có thể gửi cùng đề xuất đến giảng viên khác; chỉ xác nhận một người làm hướng dẫn chính thức.'}}</p>
              <div class="st-lecturer-list"><label v-for="c in capacities.filter(c=>!fixedLecturer || c.lecturerUserId===fixedLecturer)" :key="c.lecturerUserId" class="st-lecturer" :class="{selected:lecturerId===c.lecturerUserId}"><input v-model="lecturerId" type="radio" name="lecturer" :value="c.lecturerUserId" :disabled="busy || c.remaining<=0" /><span><strong>{{c.lecturerName}}</strong><small>{{c.specialty || 'Chưa cập nhật chuyên môn'}}</small></span><span class="st-badge" :class="c.remaining>0?'green':'gray'">{{c.remaining>0?`Còn ${c.remaining} suất`:'Hết suất'}}</span></label><p v-if="!capacities.some(c=>!fixedLecturer || c.lecturerUserId===fixedLecturer)" class="st-empty">Chưa có giảng viên phù hợp.</p></div>
            </template>
            <template v-else><h4>Kiểm tra trước khi gửi</h4><dl class="st-review"><template v-for="f in fields" :key="f.key"><dt>{{f.label}}</dt><dd>{{draft[f.key]}}</dd></template><dt>Giảng viên</dt><dd>{{lecturer?.lecturerName}}</dd><dt>Đợt đăng ký</dt><dd>{{currentPeriod?.name || 'Chưa có đợt mở'}}</dd></dl><p class="st-notice blue">Gửi yêu cầu chưa tạo đồ án và chưa giữ suất. Sau khi giảng viên đồng ý, bạn cần xác nhận người hướng dẫn chính thức.</p></template>
            <div class="st-form-actions"><template v-if="!revisionId"><button type="button" class="st-button" :disabled="busy" @click="saveDraft">Lưu nháp</button><button v-if="savedDraft" type="button" class="st-button" :disabled="busy" @click="restoreDraft">Mở bản nháp</button><button v-if="step>1" type="button" class="st-button" :disabled="busy" @click="step--">Quay lại</button></template><button v-else type="button" class="st-button" :disabled="busy" @click="selectTab('registrations')">Hủy chỉnh sửa</button><button class="st-button primary" type="submit" :disabled="!ready || (!revisionId && step>1 && !currentPeriod)">{{busy?'Đang gửi…':revisionId?'Gửi lại giảng viên':step===1?'Tiếp tục chọn giảng viên →':step===2?'Kiểm tra yêu cầu →':'Gửi yêu cầu đến giảng viên'}}</button></div><small v-if="!revisionId" class="st-hint">Bản nháp chỉ lưu trên tab trình duyệt này khi bạn bấm Lưu nháp; chưa được gửi đến giảng viên.</small>
          </form>
        </article><aside><article class="st-card"><h3>Thông tin đăng ký</h3><dl class="st-summary"><dt>Hình thức</dt><dd>{{revisionId?'Chỉnh sửa':topicId==='new'?'Tự đề xuất':'Đề tài có sẵn'}}</dd><dt>Trạng thái</dt><dd><span class="st-badge blue">{{revisionId?'Cần chỉnh sửa':'Chưa gửi'}}</span></dd><dt>Giảng viên</dt><dd>{{revision?.lecturerName || lecturer?.lecturerName || 'Chưa chọn'}}</dd><dt>Đợt đăng ký</dt><dd>{{revision?.periodName || currentPeriod?.name || 'Chưa có đợt mở'}}</dd></dl></article><article class="st-card st-tips"><h3>Gợi ý nội dung</h3><ul><li>Tên đề tài nêu rõ mục tiêu.</li><li>Mô tả vấn đề cần giải quyết.</li><li>Nội dung có thể thực hiện trong kỳ.</li><li>Kiểm tra góp ý trước khi gửi lại.</li></ul></article></aside></div>
      </template>
    </template>
    <template v-else>
      <article class="st-card"><div class="st-card-heading"><h3>Lịch sử đăng ký <small>({{history.length}})</small></h3></div><div class="st-filters"><label class="grow">Tìm kiếm<input v-model="historyQuery" type="search" placeholder="Tìm đề tài hoặc giảng viên…" /></label><label>Trạng thái<select v-model="historyStatus" aria-label="Trạng thái"><option value="">Tất cả trạng thái</option><option v-for="s in historyStates" :key="s" :value="s">{{status(s)}}</option></select></label><label>Hình thức<select v-model="historyKind" aria-label="Hình thức"><option value="">Tất cả hình thức</option><option value="joint">Đề tài + hướng dẫn</option><option value="supervision">Yêu cầu hướng dẫn</option><option value="legacy">Đăng ký đề tài cũ</option></select></label></div>
        <div class="st-table-scroll"><table><thead><tr><th>Đề tài</th><th>Giảng viên</th><th>Hình thức</th><th>Ngày gửi / Đợt</th><th>Trạng thái</th><th>Thao tác</th></tr></thead><tbody><tr v-if="!pageHistory.length"><td colspan="6" class="st-empty">{{loading?'Đang tải…':failures.length?'Lịch sử có thể chưa đầy đủ. Hãy tải lại.':history.length?'Không có đăng ký phù hợp bộ lọc.':'Bạn chưa có lịch sử đăng ký.'}}</td></tr><tr v-for="r in pageHistory" :id="r.request?`request-${r.id}`:`legacy-registration-${r.id}`" :key="r.key" :class="{target:route.query.requestId===r.id}"><td class="st-title"><strong>{{r.title}}</strong></td><td>{{r.lecturer}}</td><td><span class="st-kind">{{kindName(r.kind)}}</span></td><td>{{date(r.createdAt)}}<small class="st-hint">Đợt {{r.period}}</small></td><td><span class="st-badge" :class="tone(r.status)">{{status(r.status)}}</span><p v-if="r.reason" class="st-clamp st-feedback">{{r.reason}}</p></td><td><div class="st-row-actions"><RouterLink v-if="projectFor(r)" class="st-button compact primary" :to="{path:'/project-hub',query:{projectId:projectFor(r)!.id,tab:'projects'}}">Mở đồ án →</RouterLink><RouterLink v-if="r.request?.status==='OFFERED' && !locked" class="st-button compact primary" :to="{path:'/lecturer-confirmation',query:{requestId:r.id}}">Xác nhận giảng viên</RouterLink><button v-if="r.request?.isCombined && r.status==='REVISION_REQUIRED' && !locked" class="st-button compact primary" :disabled="!ready" @click="startRevision(r.request)">Sửa và gửi lại</button><button class="st-button compact" @click="showHistory(r)">{{r.reason?'Xem góp ý':'Xem chi tiết'}}</button></div></td></tr></tbody></table></div>
        <footer class="st-pagination"><span>Hiển thị {{pageHistory.length}} / {{filteredHistory.length}} đăng ký</span><div><span>Trang {{historyPage}} / {{historyPages}}</span><button class="st-button" :disabled="historyPage<=1" @click="historyPage--">Trước</button><button class="st-button" :disabled="historyPage>=historyPages" @click="historyPage++">Sau</button></div></footer>
      </article><p class="st-notice blue">Các lần đăng ký cũ được giữ riêng từng bản ghi để xem lại đề xuất và phản hồi. Xem lịch sử không gửi lại yêu cầu.</p>
    </template>
  </div>
  <dialog ref="dialog" class="st-dialog" aria-labelledby="st-dialog-title" @cancel.prevent="!busy && close()"><template v-if="modalTopic"><header class="st-card-heading"><h3 id="st-dialog-title">Chi tiết đề tài</h3><button class="st-button" @click="close">Đóng</button></header><dl class="st-review"><dt>Đề tài</dt><dd>{{modalTopic.title}}</dd><dt>Người đề xuất</dt><dd>{{modalTopic.proposedBy}}</dd><dt>Trạng thái</dt><dd>{{status(modalTopic.status)}}</dd><dt>Mô tả</dt><dd>{{modalTopic.description}}</dd><dt>Mục tiêu</dt><dd>{{modalTopic.objective || 'Chưa cập nhật'}}</dd><dt>Nội dung dự kiến</dt><dd>{{modalTopic.expectedContent || 'Chưa cập nhật'}}</dd><dt>Công nghệ</dt><dd>{{modalTopic.proposedTechnology || 'Chưa cập nhật'}}</dd></dl><button v-if="isAvailable(modalTopic) && !locked" class="st-button primary" :disabled="!ready" @click="registerTopic(modalTopic)">Đăng ký hướng dẫn →</button></template>
    <template v-else-if="modalHistory"><header class="st-card-heading"><h3 id="st-dialog-title">Chi tiết đăng ký</h3><button class="st-button" :disabled="busy" @click="close">Đóng</button></header><dl class="st-review"><dt>Đề tài</dt><dd>{{modalHistory.title}}</dd><dt>Giảng viên</dt><dd>{{modalHistory.lecturer}}</dd><dt>Hình thức</dt><dd>{{kindName(modalHistory.kind)}}</dd><dt>Ngày gửi</dt><dd>{{date(modalHistory.createdAt)}}</dd><dt>Đợt</dt><dd>{{modalHistory.period}}</dd><dt>Trạng thái</dt><dd>{{status(modalHistory.status)}}</dd><template v-if="modalHistory.request?.isCombined"><dt>Mô tả đã gửi</dt><dd>{{modalHistory.request.draftDescription || 'Chưa có dữ liệu'}}</dd><dt>Mục tiêu</dt><dd>{{modalHistory.request.draftObjective || 'Chưa có dữ liệu'}}</dd><dt>Nội dung dự kiến</dt><dd>{{modalHistory.request.draftExpectedContent || 'Chưa có dữ liệu'}}</dd><dt>Công nghệ</dt><dd>{{modalHistory.request.draftProposedTechnology || 'Chưa có dữ liệu'}}</dd></template><template v-if="modalHistory.reason"><dt>Góp ý của giảng viên</dt><dd class="st-feedback">{{modalHistory.reason}}</dd></template></dl><button v-if="modalHistory.registration?.status==='PENDING'" class="st-button" :disabled="!ready" @click="cancelLegacy(modalHistory.registration)">Hủy yêu cầu đăng ký cũ</button></template>
  </dialog>
</section>
</template>
