<script setup lang="ts">
import { computed,onMounted,onUnmounted,reactive,ref,watch } from 'vue'
import { useAuthStore } from '../stores/auth'
import { topicsApi } from '../features/topics/topics.api'
import type { Topic,TopicPayload } from '../features/topics/topics.types'
import { staffTopicHubApi } from '../features/topicHub/staffTopicHub.api'
import { topicStatusNames,dateVN } from '../features/topicHub/presentation'
import { HttpError } from '../api/client'
import StaffTopicDialog from './StaffTopicDialog.vue'
const auth=useAuthStore()
const items=ref<Topic[]>([]),total=ref(0),page=ref(1),search=ref(''),status=ref('')
const loading=ref(false),saving=ref(false),error=ref(''),success=ref(''),formError=ref('')
const detail=ref<Topic|null>(null),editor=ref<'create'|'edit'|null>(null),editing=ref<Topic|null>(null)
const blank=():TopicPayload=>({title:'',description:'',objective:'',expectedContent:'',proposedTechnology:''})
const form=reactive<TopicPayload>(blank())
const pages=computed(()=>Math.max(1,Math.ceil(total.value/10)))
const message=(e:unknown)=>e instanceof HttpError&&e.payload?.message?e.payload.message:'Chưa thực hiện được thao tác. Vui lòng thử lại.'
const manage=(t:Topic)=>!['IN_PROGRESS','COMPLETED'].includes(t.status)&&(auth.role==='Admin'||auth.role==='Lecturer'&&(t.proposedByUserId===auth.currentUser?.userId||['PUBLISHED','CANCELLED'].includes(t.status)))
const canDelete=(t:Topic)=>t.canDelete&&(auth.role==='Admin'||t.proposedByUserId===auth.currentUser?.userId)
const canToggle=(t:Topic)=>!t.reservedForStudentUserId&&['CANCELLED','PUBLISHED','APPROVED'].includes(t.status)&&(auth.role==='Admin'||t.proposedByUserId===auth.currentUser?.userId)
const registration=(t:Topic)=>t.reservedForStudentUserId?'Đã có sinh viên':t.isRegistrationOpen?'Đang mở đăng ký':'Đã đóng đăng ký'
let sequence=0,disposed=false,controller:AbortController|undefined,timer:ReturnType<typeof setTimeout>|undefined
async function load(){
  controller?.abort();const request=new AbortController(),version=++sequence;controller=request;loading.value=true;error.value='';items.value=[]
  try{const result=await staffTopicHubApi.topics(search.value.trim(),status.value,page.value,request.signal);if(disposed||request.signal.aborted||version!==sequence)return;items.value=result.items;total.value=result.total}
  catch(e){if(!disposed&&!request.signal.aborted&&version===sequence){error.value=message(e);total.value=0}}
  finally{if(!disposed&&version===sequence)loading.value=false}
}
watch([search,status],()=>{page.value=1;clearTimeout(timer);controller?.abort();sequence++;loading.value=true;timer=setTimeout(()=>void load(),220)})
function changePage(value:number){if(loading.value||saving.value||value<1||value>pages.value)return;page.value=value;void load()}
function edit(t?:Topic){if(saving.value||t&&!manage(t))return;detail.value=null;editing.value=t??null;editor.value=t?'edit':'create';Object.assign(form,t?{title:t.title,description:t.description,objective:t.objective??'',expectedContent:t.expectedContent??'',proposedTechnology:t.proposedTechnology??''}:blank());formError.value=''}
async function save(){
  if(saving.value||!editor.value||!form.title.trim()||!form.description.trim())return
  saving.value=true;formError.value='';error.value='';success.value=''
  try{const payload=Object.fromEntries(Object.entries(form).map(([k,v])=>[k,v.trim()])) as TopicPayload;if(editor.value==='edit'&&editing.value)await topicsApi.update(editing.value.id,payload);else await topicsApi.create(payload);if(disposed)return;editor.value=null;success.value='Đã lưu đề tài.';await load()}
  catch(e){if(!disposed)formError.value=message(e)}finally{if(!disposed)saving.value=false}
}
async function toggle(t:Topic){if(saving.value||!canToggle(t))return;saving.value=true;formError.value='';try{const result=await topicsApi.open(t.id,!t.isRegistrationOpen);if(disposed)return;detail.value=result;await load();success.value='Đã cập nhật trạng thái đăng ký.'}catch(e){if(!disposed)formError.value=message(e)}finally{if(!disposed)saving.value=false}}
async function remove(t:Topic){
  if(saving.value||!canDelete(t)||!window.confirm(`Xóa đề tài “${t.title}” và lịch sử đăng ký liên quan? Không thể hoàn tác.`))return
  saving.value=true;formError.value='';try{await topicsApi.remove(t.id);if(disposed)return;detail.value=null;if(items.value.length===1&&page.value>1)page.value--;await load();success.value='Đã xóa đề tài.'}catch(e){if(!disposed)formError.value=message(e)}finally{if(!disposed)saving.value=false}
}
onMounted(load)
onUnmounted(()=>{disposed=true;sequence++;controller?.abort();clearTimeout(timer)})
</script>
<template>
<article class="staff-card staff-directory" :aria-busy="loading||saving">
  <div class="staff-card-heading"><h3>Danh sách đề tài <span v-if="!loading&&!error">({{total}})</span></h3><div class="staff-buttons"><button type="button" class="staff-button" :disabled="loading||saving" @click="load">Làm mới</button><button type="button" class="staff-button primary" :disabled="loading||saving" @click="edit()">＋ Tạo đề tài</button></div></div>
  <div class="staff-toolbar"><label class="staff-search"><span>Tìm kiếm đề tài</span><input v-model="search" type="search" maxlength="200" placeholder="Tìm tên đề tài hoặc người đề xuất…" :disabled="saving"></label><label><span>Trạng thái</span><select v-model="status" aria-label="Trạng thái đề tài" :disabled="saving"><option value="">Tất cả trạng thái</option><option v-for="(name,key) in topicStatusNames" :key="key" :value="key">{{name}}</option></select></label></div>
  <p v-if="error" class="staff-alert" role="alert">{{error}} <button type="button" class="staff-button" @click="load">Thử lại</button></p><p v-if="success" class="staff-success" role="status">{{success}}</p>
  <p v-if="loading" class="staff-empty" role="status">Đang tải danh sách đề tài…</p>
  <template v-else-if="!error"><div class="staff-count"><span role="status">Hiển thị {{items.length}} / {{total}} đề tài</span><button v-if="search||status" class="staff-text-button" type="button" @click="search='';status=''">Xóa bộ lọc</button></div>
    <p v-if="!items.length" class="staff-empty">{{search||status?'Không có đề tài phù hợp với bộ lọc.':'Chưa có đề tài trong phạm vi được xem.'}}</p>
    <div v-else class="staff-scroll" role="region" aria-label="Danh sách đề tài" tabindex="0"><table><thead><tr><th scope="col">Đề tài / Người đề xuất</th><th scope="col">Trạng thái</th><th scope="col">Đăng ký</th><th scope="col">Thao tác</th></tr></thead><tbody><tr v-for="t in items" :key="t.id"><td class="staff-topic-title"><div class="staff-topic-identity"><span class="staff-topic-icon" aria-hidden="true">▤</span><div><strong>{{t.title}}</strong><small>Người đề xuất: {{t.proposedBy}}</small><p class="staff-description">{{t.description}}</p></div></div></td><td><span class="staff-badge" :class="t.status">{{topicStatusNames[t.status]||'Trạng thái khác'}}</span></td><td><span class="staff-registration" :class="{open:t.isRegistrationOpen&&!t.reservedForStudentUserId}">{{registration(t)}}</span></td><td><div class="staff-buttons"><button type="button" class="staff-button" :disabled="saving" @click="detail=t;formError=''">Xem chi tiết</button><button v-if="manage(t)" type="button" class="staff-button" :disabled="saving" @click="edit(t)">Sửa</button></div></td></tr></tbody></table></div>
    <nav class="staff-pagination" aria-label="Phân trang đề tài"><button type="button" class="staff-button" :disabled="loading||saving||page===1" aria-label="Trang đề tài trước" @click="changePage(page-1)">‹</button><span>Trang {{page}} / {{pages}}</span><button type="button" class="staff-button" :disabled="loading||saving||page>=pages" aria-label="Trang đề tài sau" @click="changePage(page+1)">›</button></nav>
  </template>
</article>
<StaffTopicDialog v-if="detail" title="Chi tiết đề tài" :busy="saving" @close="detail=null"><div class="staff-dialog-body"><h4>{{detail.title}}</h4><span class="staff-badge" :class="detail.status">{{topicStatusNames[detail.status]}}</span><p class="staff-muted">Người đề xuất: {{detail.proposedBy}} · Tạo ngày {{dateVN(detail.createdAt)}}</p><dl class="staff-details"><div v-for="field in [{key:'description' as const,label:'Mô tả'},{key:'objective' as const,label:'Mục tiêu'},{key:'expectedContent' as const,label:'Nội dung dự kiến'},{key:'proposedTechnology' as const,label:'Công nghệ dự kiến'}]" :key="field.key"><dt>{{field.label}}</dt><dd>{{detail[field.key]||'Chưa cập nhật'}}</dd></div></dl><p class="staff-muted">Đăng ký: {{registration(detail)}}</p><p v-if="formError" role="alert" class="staff-alert">{{formError}}</p><div class="staff-buttons"><button v-if="manage(detail)" type="button" class="staff-button primary" :disabled="saving" @click="edit(detail)">Sửa đề tài</button><button v-if="canToggle(detail)" type="button" class="staff-button" :disabled="saving" @click="toggle(detail)">{{detail.isRegistrationOpen?'Đóng đăng ký':'Mở đăng ký'}}</button><button v-if="canDelete(detail)" type="button" class="staff-button danger" :disabled="saving" @click="remove(detail)">Xóa đề tài</button></div></div></StaffTopicDialog>
<StaffTopicDialog v-if="editor" :title="editor==='create'?'Tạo đề tài':'Chỉnh sửa đề tài'" :busy="saving" @close="editor=null"><form class="staff-dialog-body staff-form" @submit.prevent="save"><label>Tên đề tài<input v-model="form.title" required maxlength="300" :disabled="saving"></label><label>Mô tả<textarea v-model="form.description" required maxlength="4000" :disabled="saving"></textarea></label><label>Mục tiêu<textarea v-model="form.objective" maxlength="2000" :disabled="saving"></textarea></label><label>Nội dung dự kiến<textarea v-model="form.expectedContent" maxlength="2000" :disabled="saving"></textarea></label><label>Công nghệ dự kiến<input v-model="form.proposedTechnology" maxlength="1000" :disabled="saving"></label><p v-if="formError" class="staff-alert" role="alert">{{formError}}</p><div class="staff-buttons"><button type="submit" class="staff-button primary" :disabled="saving||!form.title.trim()||!form.description.trim()">{{saving?'Đang lưu…':'Lưu đề tài'}}</button><button type="button" class="staff-button" :disabled="saving" @click="editor=null">Hủy</button></div></form></StaffTopicDialog>
</template>
