<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useAuthStore } from '../stores/auth'
import LecturerDirectoryView from './LecturerDirectoryView.vue'
import LecturerSupervisionView from './LecturerSupervisionView.vue'
const route = useRoute(), router = useRouter()
const auth = useAuthStore()
const isStudent = computed(() => auth.role === 'Student')
const tabs = [{ id: 'directory', label: 'Danh sách giảng viên' }, { id: 'capacity', label: 'Sức chứa giảng viên' }] as const
type Tab = typeof tabs[number]['id']
const active = computed<Tab>(() => tabs.some(t => t.id === route.query.tab) ? route.query.tab as Tab : 'directory')
const tabButtons = ref<HTMLButtonElement[]>([])
function select(tab: Tab) {
  if (active.value !== tab) void router.push({ path: '/lecturer-hub', query: { ...route.query, tab }, hash: route.hash })
}
function keydown(event: KeyboardEvent, index: number) {
  const next = event.key === 'Home' ? 0 : event.key === 'End' ? 1 :
    event.key === 'ArrowRight' || event.key === 'ArrowLeft' ? 1 - index : -1
  if (next < 0) return
  event.preventDefault(); tabButtons.value[next]?.focus(); select(tabs[next]!.id)
}
</script>
<template>
  <section class="lecturers-hub">
    <header><h2>Giảng viên và sức chứa</h2><p>Tra cứu giảng viên, chuyên môn và số suất hướng dẫn còn trống.</p></header>
    <div v-if="!isStudent" class="lecturer-tabs" role="tablist" aria-label="Giảng viên và sức chứa" aria-orientation="horizontal">
      <button v-for="(tab, index) in tabs" :id="`lecturer-tab-${tab.id}`" :key="tab.id" ref="tabButtons" type="button"
        role="tab" :aria-selected="active === tab.id" :aria-controls="`lecturer-panel-${tab.id}`" :tabindex="active === tab.id ? 0 : -1"
        :class="{ active: active === tab.id }" @click="select(tab.id)" @keydown="keydown($event, index)">
        <span class="tab-number" aria-hidden="true">{{ index + 1 }}</span>{{ tab.label }}
      </button>
    </div>
    <div :id="isStudent ? undefined : `lecturer-panel-${active}`" :role="isStudent ? undefined : 'tabpanel'" :aria-labelledby="isStudent ? undefined : `lecturer-tab-${active}`" class="lecturer-panel">
      <KeepAlive>
        <LecturerDirectoryView v-if="!isStudent && active === 'directory'" embedded />
        <LecturerSupervisionView v-else module-id="capacity" embedded />
      </KeepAlive>
    </div>
  </section>
</template>
<style scoped>
.lecturers-hub { display: grid; gap: 1.25rem; max-width: 1280px; margin: 0 auto; min-width: 0; }
header h2 { margin: 0 0 .4rem; color: #1e293b; font-size: 1.65rem; }
header p { margin: 0; color: #64748b; line-height: 1.6; }
.lecturer-tabs { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: .35rem; padding: .4rem; border: 1px solid #e1e7f0; border-radius: 14px; background: #edf2f9; }
.lecturer-tabs button { display: flex; justify-content: center; align-items: center; gap: .65rem; min-height: 52px; border: 0; border-radius: 10px; padding: .75rem 1rem; color: #596a81; background: transparent; font: inherit; font-weight: 600; cursor: pointer; }
.lecturer-tabs button.active { background: #fff; color: #2452b8; box-shadow: 0 2px 8px #243b6410; }
.tab-number { display: grid; place-items: center; width: 25px; height: 25px; border-radius: 7px; background: #dfe7f2; font-size: .8rem; }
.active .tab-number { background: #e9efff; color: #2452b8; }
.lecturer-tabs button:focus-visible { outline: 3px solid #93b4fb; outline-offset: 2px; }
.lecturer-panel { display: grid; gap: 1rem; min-width: 0; }
@media (max-width: 600px) { .lecturer-tabs button { padding: .65rem .3rem; font-size: .85rem; } .tab-number { display: none; } }
</style>
