import type { StudentListParams } from './api'

/** One place for React Query cache keys, so invalidation can never miss by a typo. */
export const queryKeys = {
  branches: ['branches'] as const,
  programs: ['programs'] as const,
  students: ['students'] as const,
  studentList: (params: StudentListParams) => ['students', 'list', params] as const,
  student: (studentId: number) => ['students', 'detail', studentId] as const,
  collections: (branchId: number, date: string) => ['collections', branchId, date] as const,
  allCollections: ['collections'] as const,
  dueReport: (branchId: number) => ['due-report', branchId] as const,
  allDueReports: ['due-report'] as const,
}
