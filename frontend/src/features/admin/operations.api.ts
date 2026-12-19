import {request} from '../../api/client'
export interface Page<T>{items:T[];total:number;page:number;pageSize:number;generatedAt?:string}
export interface AutomationJob{id:string;name:string;description:string;intervalSeconds:number;enabled:boolean;nextCheckAt:string;lastCheckedAt:string|null;lastStartedAt:string|null;lastFinishedAt:string|null;lastOutcome:string;running:boolean;version:string}
export interface JobList{generatedAt:string;summary:{total:number;enabled:number;paused:number;failed24Hours:number};items:AutomationJob[]}
export interface Run{id:string;jobId:string;name:string;status:string;summary:string;startedAt:string;finishedAt:string|null}
export interface AuditRow{id:string;createdAt:string;action:string;entityName:string;entityId:string|null;actorUserId:string|null;actorName:string;entityLabel:string;hasDetails:boolean}
export interface AuditPage extends Page<AuditRow>{actors:{id:string;name:string}[];actions:string[]}
export interface AuditDetail{id:string;action:string;createdAt:string;entityName:string;entityId:string|null;actorName:string;entityLabel:string|null;hasDetails:boolean;before:Record<string,string|null>;after:Record<string,string|null>}
export interface ErrorGroup{id:string;origin:string;code:string;message:string;severity:string;count:number;firstSeenAt:string;lastSeenAt:string;status:string;reopened:boolean;note:string;version:string;sampleId:string}
export interface ErrorPage extends Page<ErrorGroup>{days:number;summary:{total:number;open:number;investigating:number;resolved:number}}
export type Filters=Record<string,string|number|boolean>
const query=(filters:Filters)=>{const p=new URLSearchParams();for(const[k,v]of Object.entries(filters))if(v!=='')p.set(k,String(v));return p.toString()}
export const operationsApi={
 jobs:(signal?:AbortSignal)=>request<JobList>('/automation/jobs',{signal}),
 job:(j:AutomationJob,enabled:boolean)=>request('/automation/jobs/'+encodeURIComponent(j.id),{method:'PATCH',body:JSON.stringify({enabled,version:j.version})}),
 runs:(f:Filters,signal?:AbortSignal)=>request<Page<Run>>('/automation/runs?'+query(f),{signal}),
 audits:(f:Filters,signal?:AbortSignal)=>request<AuditPage>('/audit-log?'+query(f),{signal}),
 audit:(id:string,signal?:AbortSignal)=>request<AuditDetail>('/audit-log/'+encodeURIComponent(id),{signal}),
 errors:(f:Filters,signal?:AbortSignal)=>request<ErrorPage>('/system-errors?'+query(f),{signal}),
 error:(e:ErrorGroup,status:string,note:string,days:number)=>request('/system-errors/'+encodeURIComponent(e.id),{method:'PATCH',body:JSON.stringify({status,note,version:e.version,lastSeenAt:e.lastSeenAt,count:e.count,days})})
}
