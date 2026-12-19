<script setup lang="ts">
import { computed } from 'vue'
import type { GitProgressRun } from '../features/gitProgress/gitProgress.api'
import { analysisStages } from '../features/gitProgress/gitProgress.presentation'
const props = defineProps<{ report: GitProgressRun }>()
const stages = computed(() => analysisStages(props.report))
</script>
<template>
  <ol class="analysis-stages" aria-label="Các bước phân tích">
    <li v-for="(stage, index) in stages" :key="stage.label" :class="stage.state" :aria-current="stage.state === 'running' ? 'step' : undefined">
      <span class="stage-icon" aria-hidden="true">{{ stage.state === 'done' ? '✓' : stage.state === 'warning' ? '!' : index + 1 }}</span>
      <div><strong>{{ stage.label }}</strong><small>{{ stage.detail }}</small></div>
    </li>
  </ol>
</template>
<style scoped>
.analysis-stages { list-style:none; margin:1.25rem 0; padding:1rem; display:grid; grid-template-columns:repeat(4,minmax(0,1fr)); gap:1rem; background:#f8faff; border:1px solid #e5ebf5; border-radius:14px; }
li { display:flex; gap:.6rem; min-width:0; align-items:flex-start; color:#758399; font-size:.87rem; }
li div { min-width:0; } strong,small { display:block; } small { margin-top:.35rem; line-height:1.5; font-size:.75rem; font-weight:400; }
.stage-icon { display:grid; place-items:center; flex-shrink:0; width:27px; height:27px; border-radius:50%; background:#e9eef6; font-weight:700; }
.done { color:#16704d; }.done .stage-icon { background:#e1f5eb; }.running { color:#2454c5; }.running .stage-icon { background:#e3edff; }.warning { color:#9a6510; }.warning .stage-icon { background:#fff0d3; }
@media(max-width:1100px) { .analysis-stages { grid-template-columns:repeat(2,minmax(0,1fr)); } }
@media(max-width:420px) { .analysis-stages { grid-template-columns:1fr; } }
</style>
