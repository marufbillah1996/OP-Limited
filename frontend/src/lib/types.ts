// Shapes of the JSON the backend returns. All money values are whole taka; all timestamps are ISO-8601 strings.

export interface Branch {
  id: number
  name: string
  /** Three-digit code that starts every receipt number of the branch. */
  code: string
  createdAt: string
}

export interface Course {
  id: number
  programId: number
  name: string
  fee: number
  updatedAt: string
}

export interface Program {
  id: number
  name: string
  createdAt: string
  courses: Course[]
}

export interface StudentSummary {
  id: number
  name: string
  mobile: string
  branchId: number
  branchName: string
  programId: number
  programName: string
  discountPercent: number
  totalFee: number
  totalDiscount: number
  totalPayable: number
  totalPaid: number
  due: number
  enrolledAt: string
}

export interface StudentCourse {
  courseId: number
  courseName: string
  fee: number
  discount: number
  payable: number
}

export interface ReversalInfo {
  id: number
  reason: string
  reversedAt: string
  reversedByBranchId: number | null
  reversedByBranchName: string | null
}

export interface Payment {
  id: number
  receiptNo: string
  studentId: number
  branchId: number
  branchName: string
  amount: number
  receivedAt: string
  createdAt: string
  isReversed: boolean
  reversal: ReversalInfo | null
}

export interface StudentDetail extends StudentSummary {
  courses: StudentCourse[]
  payments: Payment[]
}

export interface PaymentReceipt {
  id: number
  receiptNo: string
  studentId: number
  studentName: string
  branchId: number
  branchName: string
  amount: number
  receivedAt: string
  createdAt: string
  totalPayable: number
  totalPaid: number
  due: number
}

export interface ReversalResult {
  id: number
  paymentId: number
  receiptNo: string
  studentId: number
  amount: number
  reason: string
  reversedAt: string
  totalPayable: number
  totalPaid: number
  due: number
}

export interface CollectionPayment {
  paymentId: number
  receiptNo: string
  studentId: number
  studentName: string
  studentMobile: string
  amount: number
  receivedAt: string
}

export interface CollectionReversal {
  reversalId: number
  paymentId: number
  receiptNo: string
  studentId: number
  studentName: string
  amount: number
  reason: string
  reversedAt: string
  paymentReceivedAt: string
}

export interface CollectionReport {
  branchId: number
  branchName: string
  branchCode: string
  /** Bangladesh date, YYYY-MM-DD. */
  date: string
  totalCollected: number
  totalReversed: number
  netCollection: number
  paymentCount: number
  reversalCount: number
  payments: CollectionPayment[]
  reversals: CollectionReversal[]
}

export interface ProgramDue {
  programId: number
  programName: string
  studentCount: number
  studentsWithDue: number
  totalPayable: number
  totalPaid: number
  totalDue: number
}

export interface DueReport {
  branchId: number
  branchName: string
  studentCount: number
  studentsWithDue: number
  totalPayable: number
  totalPaid: number
  totalDue: number
  programs: ProgramDue[]
}

export interface Page<T> {
  items: T[]
  totalCount: number
}
