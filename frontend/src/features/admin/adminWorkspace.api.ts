import { request } from '../../api/client'
import type { ProgressDeadlineWarning } from '../progress/progressDeadline.types'
export interface AdminProject {
  id:string;title:string;studentUserId:string;studentName:string;lecturerUserId:string;lecturerName:string
  periodId:string;periodName:string;startAt:string|null;deadlineAt:string|null;percent:number|null
  health:'overdue'|'today'|'risk'|'unknown'|'normal';attention:boolean;missingPlan:boolean;missingSchedule:boolean;warning:ProgressDeadlineWarning|null
}
export interface AdminPeriod {id:string;name:string;startsAt:string;endsAt:string;isOpen:boolean;active:boolean;daysRemaining:number}
export interface AdminDashboard {
  generatedAt:string
  summary:{students:number;lecturers:number;activeProjects:number;attentionProjects:number;missingSchedule:number;missingPlan:number;fullLecturers:number;closingPeriods:number}
  projects:AdminProject[];capacities:{lecturerId:string;name:string;currentStudents:number;maxStudents:number|null;remaining:number|null}[]
  periods:AdminPeriod[];lecturers:{id:string;name:string}[]
}
export interface ArchivedProposal {
  id:string;title:string;description:string;objective:string|null;expectedContent:string|null;proposedTechnology:string|null
  createdAt:string;status:string;proposedBy:string;legacyOriginKnown:boolean
}
export interface ProposalArchive {items:ArchivedProposal[];total:number;page:number;pageSize:number;statuses:string[]}
export const adminWorkspaceApi={
  dashboard:(signal?:AbortSignal)=>request<AdminDashboard>('/v08/admin-dashboard',{signal}),
  archive:(filters:{search:string;status:string;from:string;to:string;page:number},signal?:AbortSignal)=>{
    const qs=new URLSearchParams({page:String(filters.page),pageSize:'8'})
    for(const key of ['search','status','from','to'] as const)if(filters[key])qs.set(key,filters[key])
    return request<ProposalArchive>('/v08/proposal-archive?'+qs,{signal})
  }
}
