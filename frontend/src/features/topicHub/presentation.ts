import type { StaffRequest } from './staffTopicHub.api'
export const topicStatusNames:Record<string,string>={DRAFT:'Bản nháp',PENDING_APPROVAL:'Chờ duyệt',APPROVED:'Đã duyệt',REJECTED:'Đã từ chối',IN_PROGRESS:'Đang thực hiện',COMPLETED:'Đã hoàn thành',CANCELLED:'Đã hủy',PUBLISHED:'Đã công bố'}
export const requestStatusNames:Record<string,string>={PENDING:'Chờ phản hồi',OFFERED:'Đã đồng ý · chờ sinh viên',ACCEPTED:'Đã xác nhận',REJECTED:'Đã từ chối',CANCELLED:'Đã hủy',REVISION_REQUIRED:'Cần chỉnh sửa'}
export const requestTitle=(r:StaffRequest)=>r.isCombined?r.draftTitle?.trim()||r.topicTitle:r.topicTitle
export const requestLabel=(r:StaffRequest)=>r.source==='registration'&&r.status==='ACCEPTED'&&!r.projectId?'Đã duyệt đề tài':requestStatusNames[r.status]||'Trạng thái khác'
export const historyStatus=(r:StaffRequest)=>['ACCEPTED','REJECTED','CANCELLED'].includes(r.status)
export const dateVN=(value:string)=>Number.isFinite(Date.parse(value))?new Intl.DateTimeFormat('vi-VN',{timeZone:'Asia/Ho_Chi_Minh',day:'2-digit',month:'2-digit',year:'numeric'}).format(new Date(value)):'Chưa cập nhật'
export const initials=(value:string)=>{const words=value.trim().split(/\s+/).filter(Boolean);return(words.length>1?words[0]![0]!+words.at(-1)![0]!:value.slice(0,2)).toUpperCase()||'SV'}
