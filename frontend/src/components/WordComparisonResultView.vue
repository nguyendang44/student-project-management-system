<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { WordComparisonResult, WordFunctionSelection } from '../features/gitProgress/gitProgress.api'
const props = defineProps<{ result: WordComparisonResult; selection: WordFunctionSelection | null }>()
const needsOnly = ref(false)
const visibleRows = computed(() => props.result.items.filter(row => !needsOnly.value || row.status !== 'full'))
watch(() => props.result, () => { needsOnly.value = false })
function originalItems(id: number) {
  const ids = new Set(props.selection?.functions.find(f => f.id === id)?.sourceIds ?? [])
  return props.selection?.document.items.filter(i => ids.has(i.id)) ?? []
}
</script>
<template><div class="word-result-view">
      <section class="iw-comparison-summary"><div class="iw-heading"><h4>Kết quả đối chiếu</h4><span class="iw-state">Đã hoàn tất</span></div><div class="iw-result-metrics"><div class="iw-score"><strong>{{ result.score }}%</strong><span>có bằng chứng Git</span></div><div class="full"><strong>{{ result.full }}</strong><span>Đầy đủ</span></div><div class="partial"><strong>{{ result.partial }}</strong><span>Một phần</span></div><div class="missing"><strong>{{ result.missing }}</strong><span>Chưa tìm thấy</span></div><button type="button" class="iw-button" :aria-pressed="needsOnly" @click="needsOnly = !needsOnly">{{ needsOnly ? 'Xem tất cả nhóm' : `Xem các mục cần bổ sung (${result.partial + result.missing})` }}</button></div><p class="word-hint">Tỷ lệ phản ánh bằng chứng Git, không phải điểm môn học hay kết luận test đã pass.</p></section>
      <p v-if="result.gitCoverageWarning" class="word-scope-warning" role="status">{{ result.gitCoverageWarning }}</p>
      <details class="iw-disclosure"><summary>Cách tính tỷ lệ và phạm vi đối chiếu</summary>      <p>{{ result.full }} đầy đủ · {{ result.partial }} một phần · {{ result.missing }} chưa tìm thấy</p>
      <p class="word-hint">Tỷ lệ = (nhóm đầy đủ + 0,5 × nhóm một phần) / {{ result.items.length }} nhóm công việc × 100%. Mỗi chức năng hoặc nhóm bổ sung có trọng số bằng nhau. Mức hỗ trợ của chức năng trên 80% được xếp đầy đủ và tính 1; đúng 80% vẫn là một phần và tính 0,5. Đây là mức hỗ trợ từ Git, không phải độ giống câu chữ, điểm số hay kết luận sinh viên đã làm đúng. Nhóm Git màu đỏ không được dùng làm căn cứ.</p>
      <p v-if="result.items.every(row => row.assessmentMode === 'whole-function')" class="word-hint">% hỗ trợ từng nhóm do AI ước lượng từ toàn bộ mô tả và bằng chứng Git, không tính bằng số câu hoặc số bước triển khai.</p>
      <p v-else class="word-hint">Đây là kết quả cũ trước khi chuyển sang đối chiếu toàn chức năng. Chi tiết cũ được giữ nguyên trong lịch sử.</p>
      </details>
      <ol class="word-results">
        <li v-for="row in visibleRows" :key="row.id" :class="row.status">
          <details class="iw-word-result"><summary><span class="iw-evidence-badge" :class="row.status">{{ { full: 'Đầy đủ', partial: 'Một phần', missing: 'Chưa tìm thấy' }[row.status] }}</span><strong>{{ row.claim }}</strong><span>Xem chi tiết</span></summary>
          <strong>{{ { full: 'Đầy đủ · Đạt ngưỡng trên 80%', partial: 'Có bằng chứng một phần', missing: 'Chưa tìm thấy bằng chứng' }[row.status] }}</strong>
          <small v-if="row.location">{{ row.section }} · {{ row.location }}</small>
          <p>{{ row.claim }}</p>
          <p v-if="row.coveragePercent != null"><strong>Mức hỗ trợ{{ row.assessmentMode === 'whole-function' ? ' toàn chức năng' : ' chi tiết (kết quả cũ)' }}: {{ row.coveragePercent }}%</strong> · {{ row.reason }}</p>
          <p v-if="row.evidenceProcessing" class="word-hint">Đã đọc {{ row.evidenceProcessing.read }}/{{ row.evidenceProcessing.eligible }} dòng bằng chứng phù hợp<span v-if="row.evidenceProcessing.selectionRounds"> qua {{ row.evidenceProcessing.selectionRounds }} lượt chọn bằng chứng liên quan</span>; đánh giá toàn chức năng với {{ row.evidenceProcessing.selected }} dòng đã chọn. Không cộng hoặc lấy tỷ lệ cao nhất giữa các lượt.</p>
          <div v-if="row.assessmentMode === 'whole-function'" class="function-explanation">
            <div v-if="row.supportedAspects?.length"><strong>Phần có bằng chứng</strong><ul><li v-for="text in row.supportedAspects" :key="text">{{ text }}</li></ul></div>
            <div v-if="row.missingAspects?.length"><strong>Phần còn thiếu căn cứ</strong><ul><li v-for="text in row.missingAspects" :key="text">{{ text }}</li></ul></div>
          </div>
          <details v-if="row.details?.length" class="word-breakdown">
            <summary>Đối chiếu từng ý: {{ row.details.filter(d => d.status === 'full').length }} đầy đủ · {{ row.details.filter(d => d.status === 'partial').length }} một phần · {{ row.details.filter(d => d.status === 'missing').length }} chưa có bằng chứng</summary>
            <ol><li v-for="detail in row.details" :key="detail.id" :class="detail.status">
              <strong>{{ { full: 'Ý có bằng chứng đầy đủ', partial: 'Ý có bằng chứng một phần', missing: 'Ý chưa có bằng chứng' }[detail.status] }}</strong>
              <p>{{ detail.claim }}</p><p class="word-hint">{{ detail.reason }}</p>
              <small v-if="detail.section || detail.location">{{ detail.section }}<span v-if="detail.section && detail.location"> · </span>{{ detail.location }}</small>
              <details><summary>Xem đoạn Word chứa ý này</summary><p>{{ detail.sourceText }}</p></details>
              <details v-if="detail.evidence.length"><summary>Bằng chứng Git của ý này</summary>
                <div v-for="cite in detail.evidence" :key="cite.id"><p class="word-hint">{{ cite.title }} · {{ cite.file }}</p><pre>{{ cite.evidence }}</pre></div>
              </details>
            </li></ol>
          </details>
          <details ><summary>Xem nội dung Word gốc</summary>
            <p v-for="i in originalItems(row.id)" :key="i.id"><small>{{ i.section }} · {{ i.location }}</small><br>{{ i.text }}</p>
          </details>
          <details v-if="row.evidence.length"><summary>Xem dòng Git</summary>
            <div v-for="citation in row.evidence" :key="citation.id"><p class="word-hint">{{ citation.title }} · {{ citation.file }}</p><pre>{{ citation.evidence }}</pre></div>
          </details>
          </details>
        </li>
      </ol>
</div></template>
<style scoped>
.word-panel { border: 1px solid #cbd5e1; border-radius: 12px; padding: 1rem; min-width: 0; }
h3 { margin: 0 0 .75rem; } h4 { margin: 1rem 0 .5rem; }
.word-form, .word-actions { display: flex; flex-wrap: wrap; align-items: center; gap: .6rem; margin: 1rem 0; }
.word-field { display: grid; gap: .35rem; min-width: 0; } .word-field input { max-width: 100%; }
button, select { border: 1px solid #cbd5e1; padding: .5rem .7rem; border-radius: 6px; font: inherit; background: var(--surface, #fff); color: inherit; cursor: pointer; }
button:disabled { opacity: .5; cursor: default; } button:focus-visible, textarea:focus-visible, select:focus-visible { outline: 2px solid #2563eb; outline-offset: 2px; }
.word-submit { background: #1d4ed8; color: #fff; border-color: #1d4ed8; }
.word-scope-warning { color: #854d0e; background: #fffbeb; border: 1px solid #fde68a; border-radius: 8px; padding: .75rem; }
.word-error { color: #b91c1c; } .word-hint, small { color: var(--text-muted, #475569); overflow-wrap: anywhere; font-size: .85rem; line-height: 1.6; }
.word-notes { margin: .7rem 0; font-size: .9rem; } summary { cursor: pointer; }
.word-status { padding: .8rem; margin-top: 1rem; border-radius: 8px; background: #eff6ff; color: #1e3a8a; font-size: .9rem; } progress { display: block; width: 100%; margin-top: .7rem; }
.word-success { color: #166534; } .word-results { padding-left: 1.5rem; }
.word-results .full > strong { color: #166534; } .word-results .partial > strong { color: #854d0e; } .word-results .missing > strong { color: #991b1b; }
.word-results li { padding: .7rem 0; border-top: 1px solid #cbd5e1; } .word-results small { display: block; } .word-results p { white-space: pre-wrap; overflow-wrap: anywhere; }
.word-results pre { white-space: pre-wrap; overflow-wrap: anywhere; background: rgba(100,116,139,.09); padding: .7rem; }
</style>
