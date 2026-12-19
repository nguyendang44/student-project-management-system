import type { GitProgressRun, GitProgressRunListItem } from './gitProgress.api'
import { incompleteGit, safeDiffReadComplete } from './gitProgress.coverage'

export function runLabel(run: GitProgressRunListItem, incomplete = !!run.partialCoverage): string {
  if (run.status === 'PENDING') return 'Đang chờ xử lý'
  if (run.status === 'RUNNING') return 'Đang phân tích'
  if (run.status === 'FAILED') return 'Phân tích thất bại'
  return incomplete ? 'Phân tích chưa đầy đủ' : 'Đã hoàn tất'
}

export function analysisStages(run: GitProgressRun) {
  const d = run.aiDiagnostics
  const running = run.status === 'RUNNING'
  const diffDone = safeDiffReadComplete(d)
  const groupingDone = (d?.grouping?.stage === 'complete' || d?.featureReportStatus === 'accepted') &&
    !['error', 'grouping-incomplete'].includes(d?.featureReportStatus || '') && !(d?.featureEvidenceOmitted ?? 0)
  const incomplete = incompleteGit(run)
  const batches = (d?.plannedBatches ?? 0) > 0
    ? `${d?.completedBatches ?? 0}/${d!.plannedBatches} lượt` : null
  const gitKnown = run.totalFiles > 0 || run.totalCommits > 0 || (d?.sentFiles ?? 0) > 0 ||
    (d?.plannedBatches ?? 0) > 0 || ['complete', 'partial', 'no-readable-patch'].includes(d?.coverageStatus || '')
  type State = 'done' | 'running' | 'warning' | 'waiting'
  return [
    { label: 'Đọc Git', state: (d?.gitSourcePartialCoverage ? 'warning' : gitKnown ? 'done' : running ? 'running' : 'waiting') as State,
      detail: d?.gitSourcePartialCoverage ? 'Nguồn Git chưa đủ' : gitKnown ? 'Đã nhận dữ liệu Git' : running ? 'Đang lấy dữ liệu' : 'Chưa có dữ liệu' },
    { label: 'Phân tích diff', state: (diffDone ? 'done' : running && !groupingDone ? 'running' : d && incomplete ? 'warning' : 'waiting') as State,
      detail: diffDone ? `${batches} · đã đọc đủ` : batches ?? (running ? 'Đang chuẩn bị' : 'Chưa có dữ liệu tiến trình') },
    { label: 'Gom chức năng', state: (groupingDone ? 'done' : d?.grouping?.stage === 'incomplete' || d?.featureReportStatus === 'grouping-incomplete' || d?.featureReportStatus === 'error' ? 'warning' : running && !!d?.grouping ? 'running' : 'waiting') as State,
      detail: groupingDone ? 'Đã gom xong' : d?.grouping && d.grouping.localTotal > 0 ? `${d.grouping.localCompleted}/${d.grouping.localTotal} cụm đã đạt` : 'Chờ kết quả tổng hợp' },
    { label: 'Hoàn tất', state: (run.status === 'FAILED' || run.status === 'COMPLETED' && incomplete ? 'warning' : run.status === 'COMPLETED' ? 'done' : 'waiting') as State,
      detail: runLabel(run, incomplete) },
  ]
}
