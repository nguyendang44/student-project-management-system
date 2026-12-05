<script setup lang="ts">
import { computed } from 'vue'
import { matchesListSearch } from '../utils/listSearch'
const props = withDefaults(defineProps<{ modelValue: string; items: readonly unknown[]; label?: string; placeholder?: string }>(), {
  label: 'Tìm kiếm trong danh sách', placeholder: 'Nhập từ khóa, có thể gõ không dấu…',
})
const emit = defineEmits<{ 'update:modelValue': [string] }>()
const shown = computed(() => props.items.filter(item => matchesListSearch(item, props.modelValue)).length)
</script>
<template>
  <div class="list-search" role="search" :aria-label="'Bộ lọc: ' + label">
    <label><span>{{ label }}</span><input type="search" :value="modelValue" maxlength="200" :placeholder="placeholder" @input="emit('update:modelValue', ($event.target as HTMLInputElement).value)"></label>
    <button v-if="modelValue" type="button" @click="emit('update:modelValue', '')">Xóa tìm kiếm</button>
    <p class="scope" aria-live="polite">{{ shown }}/{{ items.length }} mục trong dữ liệu đã tải. Chỉ lọc danh sách, không thay đổi dữ liệu hoặc điểm số.</p>
    <p v-if="modelValue.trim() && !shown" class="empty" role="status">Không có kết quả phù hợp. Thử từ khóa khác hoặc xóa tìm kiếm.</p>
  </div>
</template>
<style scoped>
.list-search { display:flex; flex-wrap:wrap; align-items:end; gap:.5rem; margin:.8rem 0; min-width:0; }
label { display:grid; gap:.4rem; flex:1; min-width:min(220px,100%); font-size:.85rem; font-weight:600; color:#42526b; }
input { width:100%; min-width:0; box-sizing:border-box; border:1px solid #cfd9e7; border-radius:7px; padding:.65rem .75rem; background:#fff; color:#1e293b; font:inherit; }
button { border:1px solid #cfd9e7; border-radius:7px; padding:.65rem .75rem; background:#fff; color:#365079; font:inherit; cursor:pointer; }
.scope,.empty { flex-basis:100%; margin:.15rem 0; font-size:.8rem; line-height:1.5; color:#64748b; } .empty { color:#805500; }
input:focus-visible,button:focus-visible { outline:3px solid #93b4fb; outline-offset:2px; }
</style>
