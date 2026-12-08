<script setup lang="ts">
import {computed,onMounted,onUnmounted,reactive,ref,watch} from 'vue'
import AppIcon from '../components/AppIcon.vue'
import {adminWorkspaceApi,type ProposalArchive,type ArchivedProposal} from '../features/admin/adminWorkspace.api'
import '../styles/adminWorkspace.css'
const filters=reactive({search:'',status:'',from:'',to:'',page:1}),data=ref<ProposalArchive|null>(null),selectedId=ref('')
const loading=ref(true),error=ref(''),selected=computed(()=>data.value?.items.find(p=>p.id===selectedId.value))
let controller:AbortController|undefined,sequence=0,disposed=false
const label=(status:string)=>({PENDING_APPROVAL:'Chờ duyệt',REJECTED:'Đã từ chối',APPROVED:'Đã duyệt',PUBLISHED:'Đã công bố',DRAFT:'Bản nháp',IN_PROGRESS:'Đang thực hiện',COMPLETED:'Đã hoàn thành',CANCELLED:'Đã hủy'}[status]||'Chưa xác định')
const statusLabel=(p:ArchivedProposal)=>p.status==='PENDING_APPROVAL'&&p.legacyOriginKnown?'Chờ duyệt theo quy trình cũ':label(p.status)
const day=(s:string)=>Number.isFinite(Date.parse(s))?new Intl.DateTimeFormat('vi-VN',{timeZone:'Asia/Ho_Chi_Minh',year:'numeric',month:'2-digit',day:'2-digit'}).format(new Date(s)):'Chưa có dữ liệu'
const pages=computed(()=>Math.max(1,Math.ceil((data.value?.total||0)/8)))
async function load(){
 controller?.abort();const seq=++sequence
 if(filters.from && filters.to && filters.from>filters.to){loading.value=false;error.value='Ngày bắt đầu phải trước hoặc bằng ngày kết thúc.';return}
 const req=new AbortController();controller=req;loading.value=true
 try{const result=await adminWorkspaceApi.archive({...filters},req.signal);if(disposed||seq!==sequence)return
  data.value=result;filters.page=result.page;error.value='';selectedId.value=result.items.find(p=>p.id===selectedId.value)?.id||result.items[0]?.id||''
 }catch(e){if(!req.signal.aborted&&!disposed&&seq===sequence){filters.page=data.value?.page??1;error.value=e instanceof Error?e.message:'Không thể tải lịch sử đề xuất.'}}
 finally{if(seq===sequence&&!disposed)loading.value=false}
}
function search(){filters.page=1;void load()}
async function changePage(delta:number){if(loading.value)return;filters.page+=delta;await load()}
function detail(p:ArchivedProposal){selectedId.value=p.id;document.getElementById('proposal-archive-details')?.scrollIntoView({behavior:'smooth',block:'center'})}
watch(()=>[filters.status,filters.from,filters.to],search)
onMounted(()=>void load());onUnmounted(()=>{disposed=true;controller?.abort()})
</script>
<template>
<section class="admin-workspace proposal-archive">
 <header class="aw-heading"><div><h2>Lịch sử đề xuất <span class="aw-badge outline">Chỉ xem</span></h2><p>Tra cứu các đề xuất được lưu từ quy trình đăng ký trước đây.</p></div><button class="aw-button primary" :disabled="loading" @click="load"><AppIcon name="automation" :size="17" />{{loading?'Đang tải…':'Làm mới'}}</button></header>
 <div class="aw-notice blue aw-archive-notice"><AppIcon name="reports" :size="24" /><p>Dữ liệu lưu trữ được giữ nguyên. Đăng ký mới được thực hiện tại Đề tài và đăng ký.</p><RouterLink class="aw-button" to="/topic-hub">Mở Đề tài và đăng ký →</RouterLink></div>
 <p v-if="error" class="aw-notice red" role="alert">{{error}} <span v-if="data">Chưa tải được kết quả mới; nội dung đang hiển thị là lần tải trước.</span></p>
 <article class="aw-card"><div class="aw-card-heading"><h3>Đề xuất đã lưu <span class="aw-count">{{data?.total??'—'}}</span></h3></div><form class="aw-filters archive-filters" @submit.prevent="search"><label class="grow">Tìm đề tài hoặc người đề xuất<input v-model="filters.search" type="search" maxlength="200" placeholder="Nhập tên đề tài, sinh viên…" /></label><label>Trạng thái lưu trữ<select v-model="filters.status" aria-label="Trạng thái lưu trữ"><option value="">Tất cả trạng thái</option><option v-for="s in data?.statuses||[]" :key="s" :value="s">{{label(s)}}</option></select></label><label>Từ ngày<input v-model="filters.from" type="date" :max="filters.to||undefined" /></label><label>Đến ngày<input v-model="filters.to" type="date" :min="filters.from||undefined" /></label><button class="aw-button" type="submit" :disabled="loading">Tìm kiếm</button></form>
  <div class="aw-table-scroll"><table><thead><tr><th>Đề tài</th><th>Người đề xuất</th><th>Ngày tạo</th><th>Trạng thái lưu trữ</th><th>Thao tác</th></tr></thead><tbody><tr v-if="loading&&!data"><td colspan="5" class="aw-empty">Đang tải lịch sử đề xuất…</td></tr><tr v-else-if="!data?.items.length"><td colspan="5" class="aw-empty">{{error?'Chưa tải được dữ liệu.':filters.search||filters.status||filters.from||filters.to?'Không có đề xuất phù hợp bộ lọc.':'Chưa có đề xuất lưu trữ.'}}</td></tr><tr v-for="p in data?.items||[]" :key="p.id" :class="{selected:selectedId===p.id}"><td class="aw-project-title"><strong>{{p.title}}</strong><p class="aw-clamp">{{p.description}}</p></td><td>{{p.proposedBy}}</td><td>{{day(p.createdAt)}}</td><td><span class="aw-badge" :class="p.status==='PENDING_APPROVAL'?'amber':p.status==='REJECTED'?'red':'gray'">{{statusLabel(p)}}</span><small>Không xử lý tại màn hiện tại.</small><small v-if="!p.legacyOriginKnown">Chưa có dữ liệu xác định nguồn quy trình.</small></td><td><button class="aw-button compact" @click="detail(p)">Xem chi tiết</button></td></tr></tbody></table></div><footer class="aw-pagination"><span>Hiển thị {{data?.items.length??0}} / {{data?.total??'—'}} đề xuất</span><div><button class="aw-button compact" :disabled="loading||filters.page<=1" @click="changePage(-1)">Trước</button><span>Trang {{data?.page??filters.page}} / {{pages}}</span><button class="aw-button compact" :disabled="loading||filters.page>=pages" @click="changePage(1)">Sau</button></div></footer>
 </article>
 <article v-if="selected" id="proposal-archive-details" class="aw-card"><div class="aw-card-heading"><h3>Chi tiết đề xuất</h3><span class="aw-badge outline">Bản lưu trữ</span></div><dl class="aw-archive-facts"><dt>Tên đề tài</dt><dd>{{selected.title}}</dd><dt>Người đề xuất</dt><dd>{{selected.proposedBy}}</dd><dt>Ngày tạo</dt><dd>{{day(selected.createdAt)}}</dd><dt>Trạng thái gốc</dt><dd><span class="aw-badge" :class="selected.status==='PENDING_APPROVAL'?'amber':'gray'">{{statusLabel(selected)}}</span></dd></dl><dl class="aw-archive-content"><dt>Mô tả</dt><dd>{{selected.description||'Chưa có dữ liệu'}}</dd><dt>Mục tiêu</dt><dd>{{selected.objective||'Chưa có dữ liệu'}}</dd><dt>Nội dung dự kiến</dt><dd>{{selected.expectedContent||'Chưa có dữ liệu'}}</dd><dt>Công nghệ dự kiến</dt><dd>{{selected.proposedTechnology||'Chưa có dữ liệu'}}</dd></dl><p v-if="!selected.legacyOriginKnown" class="aw-notice amber">Chưa có bản ghi xác định nguồn quy trình cho đề xuất này. Hệ thống giữ nguyên trạng thái đã lưu.</p><p class="aw-notice">Xem lại dữ liệu không làm thay đổi đề xuất hoặc tạo yêu cầu mới.</p></article>
</section>
</template>
