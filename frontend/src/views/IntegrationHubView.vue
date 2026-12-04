<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import GitHubV10View from './GitHubV10View.vue'
import CodeAnalysisV11View from './CodeAnalysisV11View.vue'
import WeeklyReportsView from './WeeklyReportsView.vue'
import { integrationTabs, provideIntegrationContext, type IntegrationTab } from '../features/integration/integration.context'

const route = useRoute(), router = useRouter()
const context = provideIntegrationContext()
const { projects, projectId, project, loading, writeBusy, error } = context
const active = computed<IntegrationTab>(() => integrationTabs.some(t => t.id === route.query.tab)
  ? route.query.tab as IntegrationTab : 'analysis')
const component = computed(() => ({ repositories: GitHubV10View, analysis: CodeAnalysisV11View, weekly: WeeklyReportsView })[active.value])
const tabButtons = ref<HTMLButtonElement[]>([])
function select(id: IntegrationTab) {
  if (active.value !== id) void router.push({ path: '/ai-analysis', query: { ...route.query,
    projectId: projectId.value || undefined, repositoryId: context.repositoryId.value || undefined,
    runId: context.reportId.value || undefined, tab: id } })
}
function keydown(event: KeyboardEvent, index: number) {
  const last = integrationTabs.length - 1
  const next = event.key === 'Home' ? 0 : event.key === 'End' ? last :
    event.key === 'ArrowRight' ? (index + 1) % (last + 1) : event.key === 'ArrowLeft' ? (index + last) % (last + 1) : -1
  if (next < 0) return
  event.preventDefault(); tabButtons.value[next]?.focus(); select(integrationTabs[next]!.id)
}
</script>

<template>
  <section class="integration-hub">
    <header class="hub-heading">
      <h2>GitHub và báo cáo</h2>
      <p>Liên kết repository, xem phân tích AI và nộp báo cáo tuần của cùng một đồ án.</p>
    </header>
    <div class="hub-tabs" role="tablist" aria-label="GitHub và báo cáo" aria-orientation="horizontal">
      <button v-for="(tab, index) in integrationTabs" :id="`hub-tab-${tab.id}`" :key="tab.id"
        ref="tabButtons" type="button" role="tab" :aria-selected="active === tab.id"
        :aria-controls="`hub-panel-${tab.id}`" :tabindex="active === tab.id ? 0 : -1"
        :class="{ active: active === tab.id }" @click="select(tab.id)" @keydown="keydown($event, index)">
        <span class="tab-number" aria-hidden="true">{{ index + 1 }}</span>{{ tab.label }}
      </button>
    </div>
    <section class="hub-project">
      <label for="hub-project">Đồ án đang làm việc</label>
      <select id="hub-project" v-model="projectId" :disabled="loading || writeBusy || !projects.length">
        <option v-if="!projects.length" value="">{{ loading ? 'Đang tải đồ án…' : 'Chưa có đồ án được phép truy cập' }}</option>
        <option v-for="item in projects" :key="item.id" :value="item.id">{{ item.topicTitle }} · {{ item.studentName }}</option>
      </select>
      <p v-if="project">Sinh viên: <strong>{{ project.studentName }}</strong><span>Giảng viên: <strong>{{ project.lecturerName }}</strong></span></p>
    </section>
    <p v-if="error" class="hub-error" role="alert">{{ error }}</p>
    <div :id="`hub-panel-${active}`" role="tabpanel" :aria-labelledby="`hub-tab-${active}`" class="hub-panel">
      <KeepAlive><component :is="component" /></KeepAlive>
    </div>
  </section>
</template>

<style scoped>
.integration-hub { display: grid; gap: 1.25rem; max-width: 1280px; margin: 0 auto; min-width: 0; }
.hub-heading h2 { margin: 0 0 .4rem; color: #1e293b; font-size: 1.65rem; }
.hub-heading p { margin: 0; color: #64748b; line-height: 1.6; }
.hub-tabs { display: grid; grid-template-columns: repeat(3, minmax(170px, 1fr)); gap: .35rem; padding: .4rem; border: 1px solid #e1e7f0; border-radius: 14px; background: #edf2f9; overflow-x: auto; }
.hub-tabs button { display: flex; justify-content: center; align-items: center; gap: .65rem; min-height: 52px; border: 0; border-radius: 10px; padding: .75rem 1rem; color: #596a81; background: transparent; font: inherit; font-weight: 600; cursor: pointer; white-space: nowrap; }
.hub-tabs button.active { background: #fff; color: #2452b8; box-shadow: 0 2px 8px #243b6410; }
.tab-number { display: grid; place-items: center; width: 25px; height: 25px; border-radius: 7px; background: #dfe7f2; font-size: .8rem; }
.active .tab-number { background: #e9efff; color: #2452b8; }
.hub-project { display: grid; gap: .6rem; border: 1px solid #e1e7f0; border-radius: 12px; padding: 1rem 1.25rem; background: #fff; }
.hub-project label { font-size: .85rem; font-weight: 650; color: #42526b; }
.hub-project select { width: 100%; min-height: 44px; padding: .65rem .75rem; border: 1px solid #cfd9e7; border-radius: 8px; background: #fff; color: #1e293b; font: inherit; }
.hub-project p { margin: 0; color: #718096; font-size: .85rem; }
.hub-project p span { margin-left: 1.25rem; }
.hub-error { color: #b91c1c; background: #fff1f2; padding: .8rem 1rem; border-radius: 8px; }
.hub-panel { min-width: 0; }
.hub-tabs button:focus-visible, select:focus-visible { outline: 3px solid #93b4fb; outline-offset: 2px; }
@media (max-width: 650px) { .hub-tabs { grid-template-columns: repeat(3, minmax(0, 1fr)); } .hub-tabs button { padding: .65rem .3rem; min-height: 54px; font-size: .8rem; line-height: 1.4; white-space: normal; } .tab-number { display: none; } .hub-project p span { display: block; margin: .35rem 0 0; } }
</style>
