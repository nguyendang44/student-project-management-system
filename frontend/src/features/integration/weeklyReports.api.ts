import { request, requestFile } from '../../api/client'

export interface WeeklyReport {
  id: string; projectId: string; studentUserId: string; gitProgressRunId: string | null
  title: string; weekStart: string; weekEnd: string; summary: string
  fileName: string; fileSize: number; createdAt: string
  canDelete?: boolean; hasComparison?: boolean | null
  lastComparisonId?: string | null; lastComparisonScore?: number | null; lastComparedAt?: string | null
}
export const weeklyReportsApi = {
  list: (projectId: string, signal?: AbortSignal) =>
    request<{ items: WeeklyReport[]; total: number }>(`/v11/projects/${projectId}/weekly-reports`, { signal }),
  submit: (projectId: string, values: { title: string; weekStart: string; weekEnd: string; summary: string; gitProgressRunId?: string }, file: File) => {
    const body = new FormData()
    for (const [key, value] of Object.entries(values)) if (value) body.append(key, value)
    body.append('file', file)
    return request<WeeklyReport>(`/v11/projects/${projectId}/weekly-reports`, { method: 'POST', body })
  },
  remove: (id: string) => request<void>(`/v11/weekly-reports/${id}`, { method: 'DELETE' }),
  file: (id: string, signal?: AbortSignal) => requestFile(`/v11/weekly-reports/${id}/file`, signal),
}

export function vietnamDate(): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date())
  const part = (name: string) => parts.find(p => p.type === name)!.value
  return `${part('year')}-${part('month')}-${part('day')}`
}
export function currentWeek(): { start: string; end: string } {
  const date = new Date(vietnamDate() + 'T00:00:00Z')
  date.setUTCDate(date.getUTCDate() - (date.getUTCDay() + 6) % 7)
  const start = date.toISOString().slice(0, 10)
  date.setUTCDate(date.getUTCDate() + 6)
  return { start, end: date.toISOString().slice(0, 10) }
}
