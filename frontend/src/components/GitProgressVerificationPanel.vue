<script setup lang="ts">
import { computed } from 'vue'
import type { GitProgressEvidence } from '../features/gitProgress/gitProgress.api'
import { verificationOf } from '../features/gitProgress/gitProgress.verification'
const props = defineProps<{ item: GitProgressEvidence }>()
const verification = computed(() => verificationOf(props.item))
</script>

<template>
  <div class="verification-panel" :class="verification.level">
    <strong class="verification-badge"><span aria-hidden="true">{{ verification.level === 'green' ? '✓' : verification.level === 'yellow' ? '!' : '?' }}</span> {{ verification.label }}</strong>
    <p>{{ verification.reason }}</p>
    <details v-if="verification.supported.length">
      <summary>Đã đối chiếu {{ verification.supported.length }} bước</summary>
      <ul><li v-for="(step, i) in verification.supported" :key="i">{{ step }}</li></ul>
    </details>
    <div v-if="verification.missing.length" class="missing">
      <b>Cần bổ sung hoặc kiểm tra</b>
      <ul><li v-for="(step, i) in verification.missing" :key="i">{{ step }}</li></ul>
    </div>
  </div>
</template>

<style scoped>
.verification-panel { margin: .8rem 0; padding: .85rem 1rem; border: 1px solid; border-left-width: 4px; border-radius: 8px; font-size: .9rem; overflow-wrap: anywhere; }
.green { color: #14532d; background: #f0fdf4; border-color: #86efac; }
.yellow { color: #713f12; background: #fffbeb; border-color: #fcd34d; }
.red { color: #7f1d1d; background: #fef2f2; border-color: #fca5a5; }
.verification-badge { display: inline-flex; gap: .4rem; align-items: center; }
p { margin: .45rem 0; } ul { margin: .4rem 0 0; padding-left: 1.2rem; } li + li { margin-top: .25rem; }
summary { cursor: pointer; } .missing { margin-top: .6rem; }
</style>
