import { request } from '../../api/client'
import type { StatisticsData } from './statistics.types'
export const statisticsApi = {
  get: (filters: { periodId?: string; lecturerId?: string }, signal?: AbortSignal) => {
    const params = new URLSearchParams()
    if (filters.periodId) params.set('periodId', filters.periodId)
    if (filters.lecturerId) params.set('lecturerId', filters.lecturerId)
    return request<StatisticsData>('/statistics' + (params.size ? '?' + params : ''), { signal })
  },
  list: (token?: string) => request<StatisticsData>('/statistics', { method: 'GET' }, token),
}
