<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute, useRouter, onBeforeRouteUpdate } from 'vue-router'
import ProjectOverviewView from './ProjectOverviewView.vue'
import { provideProjectHub } from '../features/projectHub/projectHub.context'
const hub = provideProjectHub()
const { projects, projectId, project, loading, busy, error } = hub
import ProjectProgressV07View from './ProjectProgressV07View.vue'
const route = useRoute(), router = useRouter()
const tabs = [
  { id:'projects',label:'Quản lý dự án' },
  { id:'milestones',label:'Milestone' },
  { id:'progress',label:'Cập nhật tiến độ' },
] as const
type Tab = typeof tabs[number]['id']
const active = computed<Tab>(() => tabs.some(tab => tab.id === route.query.tab) ? route.query.tab as Tab : 'projects')
const component = computed(() => active.value === 'projects' ? ProjectOverviewView : ProjectProgressV07View)
const tabButtons = ref<HTMLButtonElement[]>([])
onBeforeRouteUpdate((to,from) => {
  if (hub.dirty.value && (to.query.tab !== from.query.tab || to.query.projectId !== from.query.projectId)) return window.confirm('Có nội dung chưa lưu. Rời mục này và bỏ nội dung đang soạn?')
})
function chooseProject(event: Event) {
  const input = event.target as HTMLSelectElement
  if (busy.value || hub.dirty.value && !window.confirm('Có nội dung chưa lưu. Đổi đồ án và bỏ nội dung đang soạn?')) { input.value = projectId.value; return }
  hub.dirty.value = false; projectId.value = input.value
}
function select(tab: Tab) {
  if (!busy.value && active.value !== tab) void router.push({ path:'/project-hub',query:{ ...route.query,tab },hash:route.hash })
}
function keydown(event: KeyboardEvent,index: number) {
  const next = event.key === 'Home' ? 0 : event.key === 'End' ? tabs.length - 1 :
    event.key === 'ArrowRight' ? (index + 1) % tabs.length : event.key === 'ArrowLeft' ? (index + tabs.length - 1) % tabs.length : -1
  if (next < 0) return
  event.preventDefault(); tabButtons.value[next]?.focus(); select(tabs[next]!.id)
}
</script>
<template>
  <section class="projects-hub">
    <header><h2>Dự án và tiến độ</h2><p>Theo dõi kế hoạch, đầu việc và kết quả thực hiện đồ án.</p></header>
    <p v-if="error" class="ph-error" role="alert">{{ error }} <button :disabled="loading" @click="hub.refresh">Thử lại</button></p>
    <section class="ph-project" aria-label="Đồ án đang làm việc"><label for="hub-project">Đồ án đang làm việc</label><select id="hub-project" :value="projectId" @change="chooseProject" :disabled="loading || busy"><option v-if="!projects.length" value="">{{ loading ? 'Đang tải đồ án…' : 'Chưa có đồ án' }}</option><option v-for="p in projects" :key="p.id" :value="p.id">{{ p.topicTitle }} · {{ p.studentName }}</option></select><p v-if="project">Sinh viên: <strong>{{ project.studentName }}</strong> · Giảng viên: <strong>{{ project.lecturerName }}</strong></p></section>
    <div class="project-tabs" role="tablist" aria-label="Dự án và tiến độ" aria-orientation="horizontal">
      <button v-for="(tab,index) in tabs" :id="`project-tab-${tab.id}`" :key="tab.id" ref="tabButtons" type="button"
        :disabled="busy" role="tab" :aria-selected="active === tab.id" :aria-controls="`project-panel-${tab.id}`" :tabindex="active === tab.id ? 0 : -1"
        :class="{ active:active === tab.id }" @click="select(tab.id)" @keydown="keydown($event,index)">
        <span class="tab-number" aria-hidden="true">{{ index + 1 }}</span>{{ tab.label }}
      </button>
    </div>
    <div :id="`project-panel-${active}`" role="tabpanel" :aria-labelledby="`project-tab-${active}`" class="project-panel">
      <component :is="component" :module-id="active" embedded />
    </div>
  </section>
</template>
<style scoped>
.projects-hub { display:grid; gap:1.25rem; max-width:1280px; margin:0 auto; min-width:0; }
header h2 { margin:0 0 .4rem; color:#1e293b; font-size:1.65rem; } header p { margin:0; color:#64748b; line-height:1.6; }
.project-tabs { display:grid; grid-template-columns:repeat(3,minmax(0,1fr)); gap:.35rem; padding:.4rem; border:1px solid #e1e7f0; border-radius:14px; background:#edf2f9; }
.project-tabs button { display:flex; align-items:center; justify-content:center; gap:.65rem; min-height:52px; border:0; border-radius:10px; padding:.75rem 1rem; background:transparent; color:#596a81; font:inherit; font-weight:600; cursor:pointer; }
.project-tabs button.active { background:#fff; color:#2452b8; box-shadow:0 2px 8px #243b6410; }
.tab-number { display:grid; place-items:center; width:25px; height:25px; flex-shrink:0; border-radius:7px; background:#dfe7f2; font-size:.8rem; }.active .tab-number { background:#e9efff; color:#2452b8; }
.project-tabs button:focus-visible { outline:3px solid #93b4fb; outline-offset:2px; }.project-panel { display:grid; gap:1rem; min-width:0; }
@media(max-width:650px) { .project-tabs button { padding:.65rem .25rem; min-height:54px; font-size:.8rem; line-height:1.4; }.tab-number { display:none; } }
</style>

<style src="../styles/projectWorkspace.css"></style>
