import type { LecturerCapacityV06 } from '../supervision/supervision.api'
export type CapacityState = 'available' | 'full' | 'paused' | 'over' | 'unknown'
type Counts = Pick<LecturerCapacityV06, 'maxStudents' | 'currentStudents' | 'remaining'>
export function capacityState(row?: Counts): CapacityState {
  if (!row || !Number.isInteger(row.maxStudents) || !Number.isInteger(row.currentStudents) || row.maxStudents < 0 || row.currentStudents < 0) return 'unknown'
  if (row.currentStudents > row.maxStudents) return 'over'
  if (row.maxStudents === 0) return 'paused'
  return row.remaining > 0 ? 'available' : 'full'
}
export function capacityLabel(row?: Counts) {
  switch (capacityState(row)) {
    case 'available': return `Còn ${row!.remaining} suất`
    case 'full': return 'Đã đủ chỉ tiêu'
    case 'paused': return 'Không nhận hướng dẫn'
    case 'over': return 'Vượt giới hạn'
    default: return 'Chưa có dữ liệu'
  }
}
export function capacityPercent(row?: Counts) {
  if (!row || row.maxStudents <= 0) return 0
  return Math.max(0, Math.min(100, row.currentStudents / row.maxStudents * 100))
}
export function lecturerInitials(name: string) {
  const parts = name.trim().split(/\s+/).filter(Boolean)
  return (parts.length > 1 ? parts[0]!.slice(0,1) + parts[parts.length-1]!.slice(0,1) : parts[0]?.slice(0,2) || 'GV').toLocaleUpperCase('vi-VN')
}
