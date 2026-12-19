import type { MilestoneV07 } from '../progress/projectProgress.api'
export const projectStatus = (value: string) => ({ REGISTERED:'Đã đăng ký', DRAFT:'Bản nháp', IN_PROGRESS:'Đang thực hiện', COMPLETED:'Hoàn thành', CANCELLED:'Đã hủy' }[value] ?? value)
export const percentText = (value: number | null | undefined) => value == null ? '—' : new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 }).format(value) + '%'
export const dayText = (value: string | null | undefined) => value ? new Intl.DateTimeFormat('vi-VN', { timeZone:'Asia/Ho_Chi_Minh', dateStyle:'short' }).format(new Date(value)) : 'Chưa đặt'
export function sortMilestonePlan(items: readonly MilestoneV07[]) {
  const time = (date: string | null) => date && Number.isFinite(Date.parse(date)) ? Date.parse(date) : Number.POSITIVE_INFINITY
  return [...items].sort((a,b) => time(a.deadlineAt) - time(b.deadlineAt) || time(a.startAt) - time(b.startAt) || time(a.createdAt) - time(b.createdAt) || a.id.localeCompare(b.id))
}
export function remainingDays(value: string | null) {
  if (!value) return null
  const civil = (d: Date) => { const parts = new Intl.DateTimeFormat('en-US', { timeZone:'Asia/Ho_Chi_Minh',year:'numeric',month:'2-digit',day:'2-digit' }).formatToParts(d); const get=(t:string)=>parts.find(p=>p.type===t)?.value ?? ''; return Date.UTC(+get('year'), +get('month')-1, +get('day')) }
  return Math.round((civil(new Date(value))-civil(new Date())) / 86400000)
}
