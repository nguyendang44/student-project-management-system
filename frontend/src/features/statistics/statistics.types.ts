export interface StatisticsProject {
  id: string; title: string; studentName: string; studentCode: string | null
  lecturerName: string; periodName: string; status: string; percent: number | null
  deadlineAt: string | null; health: string; reports: number | null; comparedReports: number | null
}
export interface StatisticsCapacity {
  lecturerId: string; name: string; currentStudents: number; maxStudents: number | null; remaining: number | null
}
export interface StatisticsData {
  generatedAt: string; scope: 'system' | 'lecturer'; periodId: string | null; lecturerId: string | null
  periods: { id: string; name: string }[]; lecturers: { id: string; name: string }[]
  summary: {
    total: number; active: number; completed: number; overdue: number; atRisk: number
    averageProgress: number | null; knownProgress: number; unknownProgress: number
    reports: number | null; comparedReports: number | null; pendingReports: number | null
    pendingPlans: number; pendingReviews: number; pendingGuidance: number
  }
  statuses: { key: string; value: number }[]; progress: { key: string; value: number }[]
  reportsAvailable: boolean; projects: StatisticsProject[]; capacities: StatisticsCapacity[]
}
export type StatisticsListItem = StatisticsProject
