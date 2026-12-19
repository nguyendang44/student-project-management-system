import type { NotificationV08 } from './v08.api'
export type NotificationCategory = 'progress' | 'requests' | 'results' | 'plans' | 'weekly' | 'guidance' | 'system'
const categories: Record<string, NotificationCategory> = {
  PRISK:'progress', PDUE:'progress', PLATE:'progress', CRISK:'progress', CDUE:'progress', CLATE:'progress', CDEAD:'progress', CREVIEW:'progress', DUE:'progress', LATE:'progress', PDEAD:'progress',
  REGDUE:'requests', REQ:'requests', REQEV:'requests', SUB:'results', REVIEW:'results', PLAN:'plans', WEEKLY:'weekly', WORDREVIEW:'weekly', MEET:'guidance', MEETOK:'guidance',
}
export const categoryLabels: Record<NotificationCategory,string> = { progress:'Tiến độ',requests:'Yêu cầu hướng dẫn',results:'Kết quả',plans:'Kế hoạch',weekly:'Báo cáo tuần',guidance:'Nhật ký',system:'Hệ thống' }
const paths = new Set(['/milestones','/progress','/submissions','/evaluations','/guidance','/lecturer-requests','/lecturer-confirmation','/topic-registrations','/topic-hub','/project-hub','/ai-analysis'])
export function safeNotificationTarget(value: string | null | undefined): string | null {
  if (!value || !value.startsWith('/') || value.startsWith('//') || /[\u0000-\u001f\u007f\\]/u.test(value)) return null
  try {
    const url = new URL(value, 'https://notifications.invalid')
    if (url.origin !== 'https://notifications.invalid' || !paths.has(url.pathname)) return null
    if (url.pathname === '/ai-analysis' && !['history','weekly'].includes(url.searchParams.get('tab') ?? '')) return null
    return url.pathname + url.search + url.hash
  } catch { return null }
}
export function presentNotification(item: NotificationV08) {
  const parts = (item.type ?? '').split(':')
  const valid = parts[0] === 'V08' && /^[0-9a-f]{32}$/i.test(parts[2] ?? '')
  const kind = valid ? parts[1]! : ''
  const category = categories[kind] ?? 'system', code = parts[4] ?? ''
  const danger = ['PLATE','CLATE','LATE'].includes(kind) || code === 'OVERDUE' || code === 'DUE_TODAY'
  let title = 'Cập nhật hệ thống'
  if (category === 'progress') title = danger ? 'Cập nhật quá hạn hoặc đến hạn' : 'Cập nhật tiến độ đồ án'
  if (kind === 'PRISK') title = code === 'OVERDUE' ? 'Đồ án đã quá hạn' : code === 'DUE_TODAY' ? 'Đồ án đến hạn hôm nay' : 'Đồ án có nguy cơ trễ hạn'
  if (['CRISK','CDUE','CLATE'].includes(kind)) title = danger ? 'Đầu việc đã quá hạn' : 'Đầu việc cần chú ý về tiến độ'
  if (kind === 'REGDUE') title = 'Đợt đăng ký sắp kết thúc'
  if (kind === 'REQ') title = 'Sinh viên gửi yêu cầu hướng dẫn'
  if (kind === 'REQEV') title = 'Cập nhật yêu cầu hướng dẫn'
  if (kind === 'SUB') title = 'Sinh viên đã nộp kết quả Milestone'
  if (kind === 'REVIEW' || kind === 'CREVIEW') title = 'Có đánh giá và nhận xét mới'
  if (kind === 'PLAN') title = 'Cập nhật kế hoạch Milestone'
  if (kind === 'WEEKLY') title = 'Sinh viên đã nộp báo cáo tuần'
  if (kind === 'WORDREVIEW') title = 'Báo cáo tuần đã được đối chiếu'
  if (kind === 'MEET') title = 'Cập nhật nhật ký hướng dẫn'
  if (kind === 'MEETOK') title = 'Nhật ký hướng dẫn đã được xác nhận'
  const target = safeNotificationTarget(item.targetUrl)
  let action = 'Xem nội dung'
  if (target) {
    const url = new URL(target, 'https://notifications.invalid')
    if (category === 'progress') action = 'Xem tiến độ'
    else if (category === 'weekly') action = 'Xem báo cáo'
    else if (category === 'guidance') action = 'Xem nhật ký'
    else if (category === 'results') action = 'Xem kết quả'
    else if (category === 'plans') action = 'Xem kế hoạch'
    else if (category === 'requests') action = url.pathname === '/lecturer-confirmation' ? 'Chọn giảng viên' : url.searchParams.has('revisionId') ? 'Xem góp ý' : 'Xem yêu cầu'
  }
  let groupKey = 'notification:' + item.id
  const family = ['PRISK','PDUE','PLATE'].includes(kind) ? 'project' : ['CRISK','CDUE','CLATE'].includes(kind) ? 'criterion' : ['DUE','LATE'].includes(kind) ? 'milestone' : ''
  if (valid && family && /^\d{8}$/.test(parts[3] ?? '')) groupKey = `${family}:${parts[2]!.toLowerCase()}:${parts[3]}`
  return { title, category, categoryLabel:categoryLabels[category], severity:danger ? 'danger' : family ? 'warning' : kind === 'MEETOK' ? 'success' : 'info', target, action, groupKey }
}
export function groupNotifications(items: NotificationV08[]) {
  const seen = new Set<string>()
  const sorted = items.filter(item => !seen.has(item.id) && (seen.add(item.id), true)).sort((a,b) => Date.parse(b.createdAt) - Date.parse(a.createdAt) || b.id.localeCompare(a.id))
  const groups = new Map<string,{ id:string; latest:NotificationV08; entries:NotificationV08[]; presentation:ReturnType<typeof presentNotification>; unread:number }>()
  for (const item of sorted) {
    const presentation = presentNotification(item), existing = groups.get(presentation.groupKey)
    if (existing) { existing.entries.push(item); if (!item.isRead) existing.unread++ }
    else groups.set(presentation.groupKey,{id:presentation.groupKey,latest:item,entries:[item],presentation,unread:item.isRead?0:1})
  }
  return [...groups.values()]
}
