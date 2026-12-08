import {request} from '../../api/client'
export interface Period {id:string;name:string;startsAt:string;endsAt:string;startsDate:string;endsDate:string;displayEndsAt:string;isOpen:boolean;state:'open'|'expired'|'upcoming'|'closed';updatedAt:string|null}
export interface PeriodRegistration {periodId:string;studentId:string;studentName:string;studentCode:string|null;topicId:string;topicTitle:string;status:string;projectId:string|null}
export interface PeriodManagement {generatedAt:string;periods:Period[];counts:{id:string;registered:number;confirmed:number}[];registrations:PeriodRegistration[]}
export interface CalendarPeriod {name:string;startsDate:string;endsDate:string;isOpen:boolean}
export const periodManagementApi={
 get:(signal?:AbortSignal)=>request<PeriodManagement>('/registration-periods/manage',{signal}),
 create:(body:CalendarPeriod)=>request<Period>('/registration-periods/manage',{method:'POST',body:JSON.stringify(body)}),
 update:(id:string,body:CalendarPeriod)=>request<Period>('/registration-periods/manage/'+encodeURIComponent(id),{method:'PUT',body:JSON.stringify(body)}),
 status:(id:string,isOpen:boolean)=>request('/registration-periods/'+encodeURIComponent(id)+'/status',{method:'PATCH',body:JSON.stringify({isOpen})})
}
