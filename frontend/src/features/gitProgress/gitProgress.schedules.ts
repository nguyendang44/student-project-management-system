import { request } from '../../api/client'
export type GitCheckMode = 'ONCE'
export interface GitCheck {
  id: string; projectId: string; repositoryLinkId: string; repositoryUrl: string | null
  mode: GitCheckMode; intervalMinutes: number; scheduledAt: string; createdAt: string
  status: 'PENDING' | 'DISPATCHING' | 'QUEUED' | 'COMPLETED' | 'NO_CHANGES' | 'FAILED' | 'CANCELLED'
  sourceRunId: string | null; gitProgressRunId: string | null; baseSha: string; headSha: string; branch: string
  message: string; finishedAt: string | null; lastCheckedAt: string | null; lastOutcome: string
}
export const gitCheckApi = {
  list: (projectId: string, signal?: AbortSignal) => request<{ items: GitCheck[]; total: number }>(`/v11/projects/${projectId}/git-checks`, { signal }),
  create: (projectId: string, input: { repositoryLinkId: string; scheduledAt: string }) =>
    request<{ id: string; status: string }>(`/v11/projects/${projectId}/git-checks`, { method: 'POST', body: JSON.stringify({ ...input, mode: 'ONCE' }) }),
  cancel: (id: string) => request<void>(`/v11/git-checks/${id}/cancel`, { method: 'POST' }),
}
export function vietnamScheduledInstant(value: string): string | null {
  if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(value)) return null
  const date = new Date(value + ':00+07:00')
  return Number.isNaN(date.getTime()) ? null : date.toISOString()
}
