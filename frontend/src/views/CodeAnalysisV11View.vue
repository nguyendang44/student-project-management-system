<script setup lang="ts">
import { incompleteGit, INCOMPLETE_GIT_MESSAGE } from '../features/gitProgress/gitProgress.coverage'
import ListSearch from '../components/ListSearch.vue'
import { useListSearch } from '../composables/useListSearch'
import { computed, ref, watch } from 'vue'
import { useAuthStore } from '../stores/auth'
import GitProgressVerificationPanel from '../components/GitProgressVerificationPanel.vue'
import GitProgressVerificationFilter from '../components/GitProgressVerificationFilter.vue'
import { verificationOf, isReview, matchesVerification, verificationCounts, type VerificationFilter } from '../features/gitProgress/gitProgress.verification'
import type { GitProgressEvidence, GitProgressEvidenceCitation } from '../features/gitProgress/gitProgress.api'
import { useIntegrationContext } from '../features/integration/integration.context'

const auth = useAuthStore()
const { project, projectId, repositories, repositoryId, reports, reportId, report,
  loading, repositoriesLoading, reportLoading, reportsLoading, error, reloadReports } = useIntegrationContext()
function hasGitLine(value: unknown): value is GitProgressEvidenceCitation {
  if (!value || typeof value !== 'object') return false
  const citation = value as Partial<GitProgressEvidenceCitation>
  return typeof citation.file === 'string' && citation.file.trim().length > 0 &&
    typeof citation.evidence === 'string' && citation.evidence.trim().length > 0
}
const reportItems = computed<GitProgressEvidence[]>(() => {
  try {
    const items: unknown = JSON.parse(report.value?.evidenceJson || '[]')
    if (!Array.isArray(items)) return []
    return items.flatMap((item): GitProgressEvidence[] => {
      if (!item || typeof item !== 'object' || typeof item.title !== 'string' || !item.title.trim() ||
        !['ai-feature-report', 'diff-feature-report', 'diff-work-report', 'feature-rule', 'verification-review'].includes(item.source)) return []
      // This tab shows only observations with an actual nonempty Git citation.
      // Keep the saved report and the two-commit comparison screen unchanged.
      const citations: GitProgressEvidenceCitation[] = Array.isArray(item.citations) ? item.citations.filter(hasGitLine) : []
      if (!citations.length && hasGitLine(item)) citations.push({ file: item.file, evidence: item.evidence })
      return citations.length ? [{ ...item, citations }] : []
    })
  } catch { return [] }
})
const reviewCount = computed(() => reportItems.value.filter(isReview).length)
const verificationFilter = ref<VerificationFilter>('all')
watch(reportId, () => { verificationFilter.value = 'all' })
const features = computed(() => reportItems.value.filter(item => !isReview(item)))
const visibleFeatures = computed(() => features.value.filter(item => matchesVerification(item, verificationFilter.value)))
const reviews = computed(() => reportItems.value.filter(item => isReview(item) && matchesVerification(item, verificationFilter.value)))
const verificationTotals = computed(() => verificationCounts(reportItems.value))

const { listQuery, canSearch, filterList } = useListSearch(true)
</script>

<template>
  <section v-if="auth.role !== 'Student'" class="analysis-v11 iw-card">
    <header>
      <div class="iw-heading"><h3>Kết quả phân tích Git</h3><div class="iw-actions"><button type="button" class="refresh-reports" :disabled="reportsLoading || !repositoryId" @click="reloadReports">Làm mới</button><RouterLink class="iw-button primary" :to="{ path: '/git-progress', query: { projectId, repositoryId } }">Phân tích mới</RouterLink></div></div>

    </header>
    <p v-if="error" class="alert" role="alert">{{ error }}</p>
    <div class="controls">
      <label>Repository GitHub
        <select v-model="repositoryId" :disabled="loading || !repositories.length">
          <option v-if="!repositories.length" value="">Chưa có repository liên kết</option>
          <option v-for="item in repositories" :key="item.id" :value="item.id">{{ item.repositoryUrl }}</option>
        </select>
      </label>
      <label v-if="reports.length">Cặp commit đã phân tích
        <select v-model="reportId" :disabled="reportLoading || reportsLoading">
          <option v-for="item in reports" :key="item.id" :value="item.id">
            {{ item.baseSha.slice(0, 8) }} → {{ item.headSha.slice(0, 8) }} · {{ item.partialCoverage ? 'Phạm vi chưa đầy đủ' : 'Đã hoàn tất' }}
          </option>
        </select>
      </label>
    </div>
      <p v-if="reportLoading || reportsLoading || loading || repositoriesLoading" role="status">Đang tải các chức năng từ báo cáo Git…</p>
      <p v-else-if="repositoryId && !reports.length">
        Repository này chưa có báo cáo Git hoàn tất.
        <RouterLink :to="{ path: '/git-progress', query: { projectId } }">Tạo báo cáo giữa hai commit</RouterLink>
      </p>
    <div class="analysis-content">
      <section v-if="report" class="features">
        <p v-if="incompleteGit(report)" class="alert" role="alert">{{ INCOMPLETE_GIT_MESSAGE }}</p>
        <div class="iw-run-summary"><span class="iw-state" :class="{ incomplete: incompleteGit(report) }">{{ incompleteGit(report) ? 'Phạm vi chưa đầy đủ' : 'Đã hoàn tất' }}</span><span v-if="(report.aiDiagnostics?.plannedBatches ?? 0) > 0">{{ report.aiDiagnostics?.completedBatches ?? 0 }}/{{ report.aiDiagnostics?.plannedBatches }} lượt diff</span><div class="iw-run-metrics"><span><b>{{ report.totalCommits }}</b> Commit mới</span><span><b>{{ report.totalFiles }}</b> File thay đổi</span><span class="additions"><b>+{{ report.additions }}</b> Dòng thêm</span><span class="deletions"><b>−{{ report.deletions }}</b> Dòng xóa</span></div></div>
        <h3>{{ features.length }} nhóm có bằng chứng · {{ reviewCount }} nhận xét cần kiểm tra</h3>
        <p class="context">{{ project?.topicTitle }} · {{ report.baseSha.slice(0, 8) }} → {{ report.headSha.slice(0, 8) }}</p>
        <p v-if="!features.length">Báo cáo đã chọn chưa có nhóm chức năng kèm trích dẫn.</p>
        <ListSearch v-if="canSearch" v-model="listQuery" :items="reportItems" label="Tìm kiếm chức năng AI" /><GitProgressVerificationFilter v-model="verificationFilter" :counts="verificationTotals" />
        <p v-if="!visibleFeatures.length && !reviews.length">Không có nhóm ở mức xác minh đã chọn.</p>
        <article v-for="(item, index) in filterList(visibleFeatures)" :key="item.featureId || item.factId || index" class="feature">
          <details class="iw-feature"><summary><span><strong>{{ item.title }}</strong><small>{{ item.description }}</small></span><span class="iw-evidence-badge" :class="verificationOf(item).level">{{ verificationOf(item).label }}</span><span class="iw-feature-link">Xem bằng chứng Git</span></summary>
          <p>{{ item.description }}</p>
          <GitProgressVerificationPanel :item="item" />
          <details v-if="item.citations?.length">
            <summary>Xem bằng chứng Git</summary>
            <div v-for="(citation, i) in item.citations" :key="i">
              <p class="path">{{ citation.file }}</p>
              <pre>{{ citation.evidence }}</pre>
            </div>
          </details>
          </details>
        </article>
        <section v-if="reviews.length" class="iw-review-section">
          <h3>Cần kiểm tra lại ({{ reviews.length }})</h3>
          <article v-for="(item, index) in filterList(reviews)" :key="item.featureId || index" class="feature">
            <details class="iw-feature"><summary><span><strong>{{ item.title }}</strong><small>{{ item.description }}</small></span><span class="iw-evidence-badge red">Chưa đủ căn cứ</span></summary>
            <p><strong>Nhận xét cần đối chiếu lại:</strong> {{ item.description }}</p>
            <GitProgressVerificationPanel :item="item" />
            <details v-if="item.citations?.length">
              <summary>Xem dòng Git đã trích dẫn (chưa đủ chứng minh nhận xét)</summary>
              <div v-for="(citation, i) in item.citations" :key="i"><p class="path">{{ citation.file }}</p><pre>{{ citation.evidence }}</pre></div>
            </details>
            </details>
          </article>
        </section>
        <details class="iw-disclosure"><summary>Phạm vi đọc và kiểm tra AI</summary><p class="context">{{ report.summary }}</p><p class="context">Mô hình: {{ report.modelName.split('|run:')[0] }}</p><RouterLink :to="{ path: '/git-progress', query: { projectId, repositoryId, runId: report.id } }">Xem toàn bộ báo cáo Git →</RouterLink></details>
      </section>
    </div>
  </section>
</template>

<style scoped>
.analysis-v11 { display: grid; gap: 1rem; max-width: 1200px; margin: 0 auto; }
.analysis-v11 h2, .features h3 { margin: .2rem 0; }
.refresh-reports { padding: .55rem .85rem; border: 1px solid #cfd9e7; border-radius: 7px; background: #fff; color: #2452b8; font: inherit; cursor: pointer; }
.refresh-reports:disabled { opacity: .55; cursor: default; }
.refresh-reports:focus-visible { outline: 3px solid #93b4fb; outline-offset: 2px; }
.analysis-content { display: grid; gap: 1rem; align-items: start; }
.analysis-content.with-word { grid-template-columns: minmax(0, 1.25fr) minmax(0, 1fr); }
@media (max-width: 900px) { .analysis-content.with-word { grid-template-columns: minmax(0, 1fr); } }
.controls { display: flex; flex-wrap: wrap; gap: .8rem; }
.controls label { display: grid; gap: .4rem; flex: 1 1 230px; min-width: 0; }
.controls select { width: 100%; min-height: 40px; padding: .5rem; border: 1px solid #cbd5e1; border-radius: 6px; background: var(--surface, #fff); color: inherit; }
.features { min-width: 0; }
.feature { margin-top: 1rem; padding: 1rem; border: 1px solid #cbd5e1; border-radius: 10px; }
.feature h4 { margin: 0 0 .5rem; }
.feature summary { cursor: pointer; }
.feature pre { white-space: pre-wrap; overflow-wrap: anywhere; padding: .65rem; background: rgba(100,116,139,.08); }
.path { overflow-wrap: anywhere; font-size: .85rem; }
.context { color: var(--text-muted, #64748b); }
.alert { color: #b91c1c; }
</style>
