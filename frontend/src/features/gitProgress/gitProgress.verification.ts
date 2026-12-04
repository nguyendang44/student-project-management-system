import type { GitFeatureVerification, GitProgressEvidence, GitVerificationLevel } from './gitProgress.api'

export type VerificationFilter = 'all' | GitVerificationLevel
export const verificationLabels = {
  green: 'Có bằng chứng triển khai',
  yellow: 'Có bằng chứng một phần',
  red: 'Chưa đủ căn cứ xác minh',
} as const

export function verificationOf(item: GitProgressEvidence): GitFeatureVerification {
  const value = item.verification
  const level = item.source === 'verification-review' ? 'red' : value?.level
  if (value?.version === 'evidence-levels-v1' && level && level in verificationLabels) {
    return { ...value, level, label: verificationLabels[level],
      supported: Array.isArray(value.supported) ? value.supported.filter(x => typeof x === 'string') : [],
      missing: Array.isArray(value.missing) ? value.missing.filter(x => typeof x === 'string') : [] }
  }
  if (item.source === 'verification-review') return { level: 'red', label: verificationLabels.red,
    reason: 'Nhận xét chưa vượt qua kiểm tra bằng chứng.', supported: [],
    missing: ['Cần kiểm tra nhận xét và dòng Git liên quan.'], version: 'evidence-levels-v1' }
  return { level: 'yellow', label: verificationLabels.yellow,
    reason: 'Báo cáo cũ chưa có phân loại ba mức. Cần phân tích lại cặp commit để xác minh.',
    supported: [], missing: ['Chưa đánh giá theo quy tắc xác minh hiện tại.'], version: 'legacy' }
}
export function isReview(item: GitProgressEvidence): boolean { return verificationOf(item).level === 'red' }
export function matchesVerification(item: GitProgressEvidence, filter: VerificationFilter): boolean {
  return filter === 'all' || verificationOf(item).level === filter
}
export function verificationCounts(items: GitProgressEvidence[]): Record<VerificationFilter, number> {
  const counts = { all: items.length, green: 0, yellow: 0, red: 0 }
  for (const item of items) counts[verificationOf(item).level]++
  return counts
}
