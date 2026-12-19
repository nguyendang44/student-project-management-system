import type { ProgressDeadlineWarning } from '../progress/progressDeadline.types'
export interface StudentDashboardAction {
  kind: 'revision' | 'plan-revision' | 'guidance-revision' | 'milestone' | 'plan' | 'weekly'
  id: string; title: string; detail: string; deadlineAt: string | null; milestoneId: string | null; entryId: string | null
}
export interface StudentDashboardCalendarItem {
  kind: 'project' | 'milestone' | 'guidance'; id: string; title: string; at: string
  milestoneId: string | null; entryId: string | null
}
export interface StudentDashboardFeedback {
  kind: 'guidance' | 'milestone'; id: string; lecturerName: string; text: string; at: string
  milestoneId: string | null; entryId: string | null
}
export interface StudentDashboardProject {
  projectId: string; title: string; lecturerName: string; status: string; isActive: boolean
  startAt: string | null; deadlineAt: string | null; percent: number | null; warning: ProgressDeadlineWarning | null
  openMilestones: number; revisionCount: number; weeklyReportCount: number | null; nextMilestoneId: string | null
  actions: StudentDashboardAction[]; upcoming: StudentDashboardCalendarItem[]; latestFeedback: StudentDashboardFeedback | null
}
export interface StudentDashboardOverview {
  generatedAt: string; weekStart: string; weekEnd: string; weeklyReportsAvailable: boolean
  projects: StudentDashboardProject[]
}
