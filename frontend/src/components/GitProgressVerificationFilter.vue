<script setup lang="ts">
import { verificationLabels, type VerificationFilter } from '../features/gitProgress/gitProgress.verification'
defineProps<{ modelValue: VerificationFilter; counts: Record<VerificationFilter, number> }>()
defineEmits<{ 'update:modelValue': [value: VerificationFilter] }>()
const options: VerificationFilter[] = ['all', 'green', 'yellow', 'red']
</script>

<template>
  <div class="verification-filters" role="group" aria-label="Lọc theo mức xác minh">
    <button v-for="option in options" :key="option" type="button" :class="[option, { selected: modelValue === option }]"
      :aria-pressed="modelValue === option" @click="$emit('update:modelValue', option)">
      {{ option === 'all' ? 'Tất cả' : verificationLabels[option] }} <b>{{ counts[option] }}</b>
    </button>
  </div>
  <p class="verification-note">Mức xác minh phản ánh bằng chứng mã nguồn trong phạm vi so sánh. Màu xanh chưa xác nhận chạy đúng hoặc test pass. Màu đỏ được giữ để kiểm tra lại, không dùng đối chiếu Word hay tính điểm Milestone.</p>
</template>

<style scoped>
.verification-filters { display: flex; flex-wrap: wrap; gap: .5rem; margin: 1rem 0 .5rem; }
button { display: inline-flex; gap: .5rem; align-items: center; padding: .5rem .7rem; border: 1px solid #cbd5e1; border-radius: 20px; background: #fff; color: #334155; cursor: pointer; font: inherit; font-size: .85rem; }
button.selected { outline: 2px solid currentColor; outline-offset: 1px; } button:focus-visible { outline: 3px solid #2563eb; outline-offset: 3px; }
button.green { color: #166534; background: #f0fdf4; } button.yellow { color: #854d0e; background: #fffbeb; } button.red { color: #991b1b; background: #fef2f2; }
b { min-width: 1.2em; } .verification-note { font-size: .85rem; line-height: 1.6; color: var(--text-muted, #64748b); }
</style>
