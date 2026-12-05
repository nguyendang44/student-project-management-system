<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import TopicsManagementView from './TopicsManagementView.vue'
import LecturerSupervisionView from './LecturerSupervisionView.vue'
const route = useRoute(), router = useRouter()
const tabs = [{ id: 'topics', label: 'Danh sách đề tài' }, { id: 'registrations', label: 'Đăng ký đề tài' }, { id: 'requests', label: 'Yêu cầu hướng dẫn' }] as const
type Tab = typeof tabs[number]['id']
const active = computed<Tab>(() => tabs.some(t => t.id === route.query.tab) ? route.query.tab as Tab :
  typeof route.query.revisionId === 'string' ? 'registrations' : 'topics')
const panel = computed(() => active.value === 'requests' ? LecturerSupervisionView : TopicsManagementView)
const moduleId = computed(() => active.value === 'topics' ? 'topics' : active.value === 'requests' ? 'lecturerrequests' : 'topicregistrations')
const tabButtons = ref<HTMLButtonElement[]>([])
function select(tab: Tab) {
  if (active.value !== tab) void router.push({ path: '/topic-hub', query: { ...route.query, tab }, hash: route.hash })
}
function keydown(event: KeyboardEvent, index: number) {
  const last = tabs.length - 1
  const next = event.key === 'Home' ? 0 : event.key === 'End' ? last :
    event.key === 'ArrowRight' ? (index + 1) % tabs.length : event.key === 'ArrowLeft' ? (index + last) % tabs.length : -1
  if (next < 0) return
  event.preventDefault(); tabButtons.value[next]?.focus(); select(tabs[next]!.id)
}
</script>
<template>
  <section class="topics-hub">
    <header><h2>Đề tài và đăng ký</h2><p>Tra cứu đề tài, theo dõi đăng ký, gửi và xử lý yêu cầu hướng dẫn trong cùng một trang.</p></header>
    <div class="topic-tabs" role="tablist" aria-label="Đề tài và đăng ký" aria-orientation="horizontal">
      <button v-for="(tab, index) in tabs" :id="`topic-tab-${tab.id}`" :key="tab.id" ref="tabButtons" type="button"
        role="tab" :aria-selected="active === tab.id" :aria-controls="`topic-panel-${tab.id}`" :tabindex="active === tab.id ? 0 : -1"
        :class="{ active: active === tab.id }" @click="select(tab.id)" @keydown="keydown($event, index)">
        <span class="tab-number" aria-hidden="true">{{ index + 1 }}</span>{{ tab.label }}
      </button>
    </div>
    <div :id="`topic-panel-${active}`" role="tabpanel" :aria-labelledby="`topic-tab-${active}`" class="topic-panel">
      <KeepAlive><component :is="panel" :key="active" :module-id="moduleId" embedded /></KeepAlive>
    </div>
  </section>
</template>
<style scoped>
.topics-hub { display: grid; gap: 1.25rem; max-width: 1280px; margin: 0 auto; min-width: 0; }
header h2 { margin: 0 0 .4rem; color: #1e293b; font-size: 1.65rem; }
header p { margin: 0; color: #64748b; line-height: 1.6; }
.topic-tabs { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: .35rem; padding: .4rem; border: 1px solid #e1e7f0; border-radius: 14px; background: #edf2f9; }
.topic-tabs button { display: flex; justify-content: center; align-items: center; gap: .65rem; min-height: 52px; border: 0; border-radius: 10px; padding: .75rem 1rem; color: #596a81; background: transparent; font: inherit; font-weight: 600; cursor: pointer; }
.topic-tabs button.active { background: #fff; color: #2452b8; box-shadow: 0 2px 8px #243b6410; }
.tab-number { display: grid; place-items: center; width: 25px; height: 25px; border-radius: 7px; background: #dfe7f2; font-size: .8rem; }
.active .tab-number { background: #e9efff; color: #2452b8; }
.topic-tabs button:focus-visible { outline: 3px solid #93b4fb; outline-offset: 2px; }
.topic-panel { display: grid; gap: 1rem; min-width: 0; }
@media (max-width: 600px) { .topic-tabs button { padding: .65rem .3rem; font-size: .85rem; } .tab-number { display: none; } }
</style>
