import { request } from '../../api/client'
import type { TopicPage } from '../topics/topics.types'
export interface StaffRequest {
  id:string; source:'request'|'registration'; topicId:string; topicTitle:string
  description:string; objective:string|null; expectedContent:string|null; proposedTechnology:string|null
  studentUserId:string; studentName:string; studentCode:string|null
  lecturerUserId:string|null; lecturerName:string|null; periodName:string
  status:'PENDING'|'OFFERED'|'ACCEPTED'|'REJECTED'|'CANCELLED'|'REVISION_REQUIRED'; isCombined:boolean
  draftTitle:string|null; draftDescription:string|null; draftObjective:string|null
  draftExpectedContent:string|null; draftProposedTechnology:string|null; rejectionReason:string|null
  createdAt:string; updatedAt:string; projectId:string|null; canReview:boolean
}
export const staffTopicHubApi = {
  topics: (search:string, status:string, page:number, signal?:AbortSignal) => {
    const q = new URLSearchParams({search,status,page:String(page),pageSize:'10'})
    return request<TopicPage>('/topics/staff?' + q, {signal})
  },
  requests: (signal?:AbortSignal) => request<StaffRequest[]>('/lecturer-requests/overview', {signal}),
}
