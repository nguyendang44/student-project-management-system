import { request } from '../../api/client'
import type { WordComparisonResult, WordFunctionSelection } from '../gitProgress/gitProgress.api'
export interface WordComparisonHistoryItem {
  id: string; projectId: string; weeklyReportId: string | null; gitProgressRunId: string;
  fileName: string; title?: string; actorName: string; baseSha: string; headSha: string; modelName: string;
  repositoryId?: string; repositoryUrl?: string;
  ruleVersion: string; createdAt: string; completedAt: string; score: number;
  full: number; partial: number; missing: number; canDelete?: boolean; canRename?: boolean;
}
export interface WordComparisonHistoryDetail extends WordComparisonHistoryItem {
  fileHash: string; selection: WordFunctionSelection; result: WordComparisonResult;
}
export interface SavedWordComparison { id: string; score: number; completedAt: string }
export const wordComparisonHistoryApi = {
  list: (projectId: string, signal?: AbortSignal) => request<{ items: WordComparisonHistoryItem[]; total: number; repositories?: { runId: string; repositoryId: string; repositoryUrl: string }[] }>(`/v11/projects/${projectId}/word-comparisons`, { signal }),
  get: (id: string, signal?: AbortSignal) => request<WordComparisonHistoryDetail>(`/v11/word-comparisons/${id}`, { signal }),
  rename: (id: string, title: string) => request<{ id: string; title: string }>(`/v11/word-comparisons/${id}`, { method: 'PATCH', body: JSON.stringify({ title }) }),
  remove: (id: string) => request<void>(`/v11/word-comparisons/${id}`, { method: 'DELETE' }),
  save: (selectionToken: string, receipts: string[]) => request<SavedWordComparison>('/v11/word-comparisons', {
    method: 'POST', body: JSON.stringify({ selectionToken, receipts }),
  }),
}

export interface WordComparisonAnnotation {
  comparisonId: string; sourceKind: 'submitted' | 'direct' | 'unknown'; text: string
  actorName: string; updatedAt: string | null; version: string
}
export const wordComparisonNotesApi = {
  list: (projectId: string, signal?: AbortSignal) => request<{ items: WordComparisonAnnotation[] }>(`/v11/projects/${projectId}/word-comparison-annotations`, { signal }),
  get: (id: string, signal?: AbortSignal) => request<{ comparisonId: string; projectId: string; canWrite: boolean; note: WordComparisonAnnotation | null }>(`/v11/word-comparisons/${id}/note`, { signal }),
  save: (id: string, text: string, expectedVersion: string | null) => request<WordComparisonAnnotation>(`/v11/word-comparisons/${id}/note`, { method: 'PUT', body: JSON.stringify({ text, expectedVersion }) }),
}
export function wordSourceLabel(item: { weeklyReportId: string | null }, note?: WordComparisonAnnotation | null) {
  if (item.weeklyReportId) return 'Bản nộp của sinh viên'
  if (note?.sourceKind === 'submitted') return 'Bản nộp · File đã gỡ liên kết'
  if (note?.sourceKind === 'direct') return 'File chọn để đối chiếu'
  return 'Word đối chiếu · Chưa xác định nguồn'
}
