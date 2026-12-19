import { request } from '../../api/client'

export interface CapacityStudent {
  projectId: string
  studentUserId: string
  studentName: string | null
  studentCode: string | null
  topicTitle: string | null
  periodName: string | null
  status: string
}

export const capacityStudentsApi = {
  list: (lecturerId: string, signal?: AbortSignal) =>
    request<CapacityStudent[]>(`/lecturer-capacities/global/${encodeURIComponent(lecturerId)}/students`, { signal }),
}
