import { request } from '../../api/client'

export interface GitProgressRunListItem {
  id: string
  baseSha: string
  headSha: string
  modelName: string
  status: 'PENDING' | 'RUNNING' | 'COMPLETED' | 'FAILED'
  partialCoverage?: boolean
  diffReadComplete?: boolean
  groupingStatus?: string | null
  filteredLines?: number
  totalCommits: number
  totalFiles: number
  createdAt: string
  completedAt: string | null
}
export interface GitProgressFile {
  path: string
  status: string
  additions: number
  deletions: number
}
export interface GitProgressEvidenceCitation {
  file: string
  evidence: string
}
export interface GitProgressFeatureStep {
  detail: string
  citations: GitProgressEvidenceCitation[]
}
export type GitVerificationLevel = 'green' | 'yellow' | 'red'
export interface GitFeatureVerification {
  level: GitVerificationLevel
  label: string
  reason: string
  supported: string[]
  missing: string[]
  version: string
}
export interface GitProgressEvidence {
  area?: string
  file: string
  evidence: string
  title?: string | null
  citations?: GitProgressEvidenceCitation[] | null
  description: string
  factId?: string
  featureId?: string
  steps?: GitProgressFeatureStep[]
  components?: string[]
  technologies?: string[]
  verification?: GitFeatureVerification
  verificationStatus?: string
  evidenceCoverage?: string
  aiExplanation?: string | null
  source?: 'ollama' | 'diff-rule' | 'feature-rule' | 'ollama-feature' | 'ai-feature-report' | 'diff-feature-report' | 'diff-work-report' | 'verification-review'
}
export interface GitProgressRejectionDiagnostics {
  unknownId: number
  unsentFile: number
  unsentLine: number
  nonFunctionalLine: number
  weakDescription: number
  duplicate: number
  eligible: number
  invalidLength: number
  unsupportedClaim: number
  boilerplate: number
  missingAction: number
  testSetupOnly: number
  groupedTestDetail?: number
  groupedFeatureDetail?: number
  selectionLimit?: number
  semanticMismatch?: number
  supportingDetail?: number
}
export interface GitProgressGroupingProgress {
  stage: 'recognizing' | 'merging' | 'complete' | 'incomplete'
  localCompleted: number
  localTotal: number
  mergeCompleted: number
  mergeTotal: number
  failureReason?: string | null
  failureDetail?: string | null
}
export interface GitProgressAiDiagnostics {
  grouping?: GitProgressGroupingProgress | null
  groupingVersion?: string | null
  analysisStatus?: 'available' | 'timeout' | 'connection-error' | 'invalid-response' | null
  contextStatus?: 'sampled' | 'partial' | 'unavailable' | 'empty' | null
  contextExcerpts?: number
  contextFiles?: number
  eligibleFiles?: number
  fullyAnalyzedFiles?: number
  missingPatchFiles?: number
  plannedBatches?: number
  completedBatches?: number
  failedBatches?: number
  skippedLines?: number
  gitSourcePartialCoverage?: boolean | null
  truncatedBatches?: number
  coverageStatus?: 'complete' | 'partial' | 'no-readable-patch' | 'running' | 'unknown' | null
  sentFiles: number
  modelItems: number
  parsedCandidates: number
  verified: number
  ruleFallbackItems: number
  rejections: GitProgressRejectionDiagnostics
  featureGroups: number
  explanationModelItems: number
  explanationCandidates: number
  explanationAccepted: number
  explanationStatus: 'no-feature-groups' | 'not-requested' | 'empty' | 'invalid-items' | 'filtered' | 'accepted' | 'error'
  featureReportModelItems?: number
  featureReportCandidates?: number
  featureReportAccepted?: number
  featureReportRejectedEvidence?: number
  featureEvidenceLines?: number
  featureEvidenceOmitted?: number
  featureReportStatus?: 'running' | 'grouping-incomplete' | 'not-requested' | 'empty' | 'invalid-items' | 'filtered' | 'accepted' | 'error'
}
export interface GitProgressRun extends GitProgressRunListItem {
  projectId: string
  repositoryLinkId: string
  additions: number
  deletions: number
  sentFiles: number
  partialCoverage: boolean
  summary: string
  filesJson: string
  evidenceJson: string
  aiDiagnostics?: GitProgressAiDiagnostics | null
  errorMessage: string | null
  repositoryUrl: string | null
}
export interface WordReportClaim { id: number; text: string; section?: string; location?: string }
export interface WordDocumentItem extends WordReportClaim { kind: 'work' | 'plan' | 'context'; suggested: boolean; mainSection?: string | null }
export interface WordDocumentPreview {
  characters: number; paragraphs: number; tables: number; images: number; splitBlocks: number
  items: WordDocumentItem[]; warnings: string[]
}
export interface WordReportedFunction { id: number; title: string; sourceIds: number[]; kind?: 'function' | 'support' }
export interface WordFunctionSelection {
  document: WordDocumentPreview; functions: WordReportedFunction[];
  readItems: number; workItems: number; planItems: number; contextItems: number;
  comparisonId?: string | null; selectionToken?: string | null;
}
export interface WordFunctionInput { id: number; title: string; claims: WordReportClaim[]; kind?: 'function' | 'support' }
export interface WordAutomaticSelection {
  document: WordDocumentPreview
  claims: WordReportClaim[]
  readItems: number
  workItems: number
  planItems: number
  contextItems: number
}
export interface WordComparisonDetail {
  id: number; sourceId: number; sourceText: string; claim: string; status: 'full' | 'partial' | 'missing';
  reason: string; section?: string | null; location?: string | null;
  evidence: (GitProgressEvidenceCitation & { id: number; title: string })[];
}
export interface WordComparisonResult {
  gitCoverageWarning?: string | null
  proof?: string; proofs?: string[]
  score: number
  full: number
  partial: number
  missing: number
  items: {
    id: number
    claim: string
    status: 'full' | 'partial' | 'missing'
    reason?: string | null
    coveragePercent?: number | null
    details?: WordComparisonDetail[] | null
    assessmentMode?: string | null
    evidenceProcessing?: { read: number; eligible: number; selected: number; selectionRounds: number; contextCompacted: boolean } | null
    supportedAspects?: string[] | null
    missingAspects?: string[] | null
    section?: string | null
    location?: string | null
    evidence: (GitProgressEvidenceCitation & { id: number; title: string })[]
  }[]
}
export const gitProgressApi = {
  start: (repositoryId: string, baseSha: string, headSha: string, force = true, resumeRunId?: string) =>
    request<{ id: string; status: string; cached: boolean }>(`/v11/repositories/${repositoryId}/progress`, {
      method: 'POST', body: JSON.stringify({ baseSha, headSha, force, resumeRunId }),
    }),
  list: (repositoryId: string, signal?: AbortSignal) =>
    request<GitProgressRunListItem[]>(`/v11/repositories/${repositoryId}/progress`, { signal }),
  removeFailed: (id: string) => request<void>(`/v11/progress/${id}`, { method: 'DELETE' }),
  get: (id: string, signal?: AbortSignal) => request<GitProgressRun>(`/v11/progress/${id}`, { signal }),
  previewWord: (id: string, file: File, signal: AbortSignal) => {
    const body = new FormData()
    body.append('file', file)
    return request<WordDocumentPreview>(`/v11/progress/${id}/word-preview`, { method: 'POST', body, signal })
  },
  identifyWord: (id: string, file: File, signal: AbortSignal, weeklyReportId?: string) => {
    const body = new FormData()
    body.append('file', file)
    if (weeklyReportId) body.append('weeklyReportId', weeklyReportId)
    return request<WordFunctionSelection>(`/v11/progress/${id}/word-identify`, { method: 'POST', body, signal })
  },
  compareWordFunctions: (id: string, functions: WordFunctionInput[], signal: AbortSignal, selectionToken?: string) =>
    request<WordComparisonResult>(`/v11/progress/${id}/word-functions-comparison`, { method: 'POST', body: JSON.stringify({ functions, selectionToken }), signal }),
  compareWordClaims: (id: string, claims: WordReportClaim[], signal: AbortSignal) =>
    request<WordComparisonResult>(`/v11/progress/${id}/word-claims-comparison`, {
      method: 'POST', body: JSON.stringify({ claims }), signal,
    }),
  compareWord: (id: string, file: File, signal: AbortSignal) => {
    const body = new FormData()
    body.append('file', file)
    return request<WordComparisonResult>(`/v11/progress/${id}/word-comparison`, { method: 'POST', body, signal })
  },
}
