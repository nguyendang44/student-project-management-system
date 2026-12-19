import type { GitProgressAiDiagnostics } from './gitProgress.api'
export const COMPLETE_FILTERED_SCOPE_MESSAGE = 'Đã hoàn tất trong phạm vi dữ liệu được phép đọc'
export const INCOMPLETE_GIT_MESSAGE = 'Phân tích Git chưa đầy đủ. Có thể phân tích tiếp hoặc chạy lại để bổ sung; đối chiếu Word chỉ dùng các bằng chứng hợp lệ hiện có.'
export const WORD_GIT_SCOPE_WARNING = 'Phân tích Git chưa đầy đủ. Đối chiếu sử dụng các bằng chứng Git hợp lệ hiện có; tỷ lệ chỉ phản ánh phạm vi này.'
export function incompleteGit(report: { partialCoverage?: boolean; aiDiagnostics?: GitProgressAiDiagnostics | null } | null | undefined): boolean {
  if (!report) return false
  const d = report.aiDiagnostics
  return !!report.partialCoverage || !!d && (
    ['partial', 'no-readable-patch'].includes(d.coverageStatus || '') ||
    ['timeout', 'connection-error', 'invalid-response'].includes(d.analysisStatus || '') ||
    ['error', 'grouping-incomplete'].includes(d.featureReportStatus || '') ||
    (d.missingPatchFiles || 0) > 0 ||
    (d.truncatedBatches || 0) > 0 || (d.failedBatches || 0) > 0 || (d.featureEvidenceOmitted || 0) > 0 ||
    (d.plannedBatches || 0) > (d.completedBatches || 0) || (d.eligibleFiles || 0) > (d.fullyAnalyzedFiles || 0))
}

export function safeDiffReadComplete(d: GitProgressAiDiagnostics | null | undefined): boolean {
  return !!d && d.coverageStatus === 'complete' && d.analysisStatus === 'available' &&
    (d.plannedBatches ?? 0) > 0 && d.completedBatches === d.plannedBatches &&
    (d.missingPatchFiles ?? 0) === 0 && (d.failedBatches ?? 0) === 0 && (d.truncatedBatches ?? 0) === 0 &&
    d.fullyAnalyzedFiles === d.eligibleFiles
}
