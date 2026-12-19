import type { GuidanceV08 } from './v08.api'
const zone = 'Asia/Ho_Chi_Minh'
const full = new Intl.DateTimeFormat('en-GB', { timeZone:zone, day:'2-digit', month:'2-digit', year:'numeric', hour:'2-digit',minute:'2-digit',hourCycle:'h23' })
const day = new Intl.DateTimeFormat('en-GB', { timeZone:zone, day:'2-digit',month:'2-digit',year:'numeric' })
const parts = new Intl.DateTimeFormat('en-GB', { timeZone:zone,year:'numeric',month:'2-digit',day:'2-digit',hour:'2-digit',minute:'2-digit',hourCycle:'h23' })
export function meetingFields(value = new Date().toISOString()) {
  const date = new Date(value)
  if (!Number.isFinite(date.getTime())) return { date:'',time:'' }
  const values = Object.fromEntries(parts.formatToParts(date).map(p=>[p.type,p.value]))
  return { date:`${values.year}-${values.month}-${values.day}`,time:`${values.hour}:${values.minute}` }
}
export function meetingIso(date: string, time: string): string | null {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(date) || !/^([01]\d|2[0-3]):[0-5]\d$/.test(time)) return null
  const candidate = new Date(`${date}T${time}:00+07:00`)
  if (!Number.isFinite(candidate.getTime())) return null
  const roundtrip = meetingFields(candidate.toISOString())
  return roundtrip.date === date && roundtrip.time === time ? candidate.toISOString() : null
}
export const guidanceDate = (value?: string | null, dateOnly=false) => value && Number.isFinite(Date.parse(value)) ? (dateOnly?day:full).format(new Date(value)).replace(',',' ·') : 'Chưa ghi nhận'
export function guidanceStatus(entry: GuidanceV08) {
  return entry.lecturerConfirmedAt || entry.status === 'CONFIRMED' ? 'CONFIRMED' : entry.status === 'CHANGES_REQUESTED' ? 'CHANGES_REQUESTED' : 'PENDING'
}
export const guidanceLabels = { PENDING:'Chờ xác nhận', CHANGES_REQUESTED:'Cần bổ sung', CONFIRMED:'Đã xác nhận' }
export const guidanceTitle = (entry: GuidanceV08) => entry.title?.trim() || entry.summary?.split(/\r?\n/).find(s=>s.trim())?.slice(0,100) || 'Buổi hướng dẫn'
