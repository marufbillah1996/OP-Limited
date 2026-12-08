import { API_BASE_URL } from './config'
import type {
  Branch,
  CollectionReport,
  Course,
  DueReport,
  Page,
  PaymentReceipt,
  Program,
  ReversalResult,
  StudentDetail,
  StudentSummary,
} from './types'

/** How long we wait for the server before telling the user it is not answering. */
const REQUEST_TIMEOUT_MS = 20_000

interface ProblemBody {
  title?: string
  detail?: string
  code?: string
  errors?: Record<string, string[]>
  [key: string]: unknown
}

/**
 * Every failed request becomes an ApiError whose `message` is already written for the person
 * at the counter. Screens show `message` (and `fieldErrors`) - they never have to guess.
 */
export class ApiError extends Error {
  /** HTTP status, or 0 when the server could not be reached at all. */
  readonly status: number
  /** Stable machine-readable code from the backend, e.g. "amount_exceeds_due". */
  readonly code: string
  /** Messages per input field for 400 responses. */
  readonly fieldErrors: Record<string, string[]>

  constructor(status: number, code: string, message: string, fieldErrors: Record<string, string[]> = {}) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.code = code
    this.fieldErrors = fieldErrors
  }

  /** The request never got an answer: server down, no network, or timed out. */
  get isUnreachable(): boolean {
    return this.status === 0
  }

  /** First message for a field, if the server complained about it. */
  field(name: string): string | undefined {
    return this.fieldErrors[name]?.[0]
  }
}

const FALLBACK_MESSAGES: Record<number, string> = {
  400: 'Some of the information entered is not valid. Please check it and try again.',
  404: 'This record could not be found. It may not exist any more.',
  409: 'This conflicts with something that is already saved.',
  422: 'This action is not allowed.',
  429: 'Too many requests. Please wait a moment and try again.',
  502: 'The server is temporarily unavailable. Please try again in a moment.',
  503: 'The server is temporarily unavailable. Please try again in a moment.',
  504: 'The server is temporarily unavailable. Please try again in a moment.',
}

export function toApiError(status: number, body: unknown): ApiError {
  const problem = (body && typeof body === 'object' ? body : {}) as ProblemBody
  const fallback =
    FALLBACK_MESSAGES[status] ??
    (status >= 500
      ? 'Something went wrong on the server. Nothing was saved - please try again.'
      : 'The request could not be completed. Please try again.')

  const detail = typeof problem.detail === 'string' && problem.detail.trim() !== '' ? problem.detail : fallback
  const code = typeof problem.code === 'string' ? problem.code : `http_${status}`
  const fieldErrors = problem.errors && typeof problem.errors === 'object' ? problem.errors : {}
  return new ApiError(status, code, detail, fieldErrors)
}

interface RequestOptions {
  body?: unknown
  idempotencyKey?: string
  signal?: AbortSignal
}

interface ApiResponse<T> {
  data: T
  headers: Headers
}

async function request<T>(method: string, path: string, options: RequestOptions = {}): Promise<ApiResponse<T>> {
  const controller = new AbortController()
  let timedOut = false
  const timer = setTimeout(() => {
    timedOut = true
    controller.abort()
  }, REQUEST_TIMEOUT_MS)

  // React Query cancels requests it no longer needs (e.g. the user typed another search letter).
  const onOuterAbort = () => controller.abort()
  options.signal?.addEventListener('abort', onOuterAbort)

  const headers: Record<string, string> = { Accept: 'application/json' }
  if (options.body !== undefined) headers['Content-Type'] = 'application/json'
  if (options.idempotencyKey) headers['Idempotency-Key'] = options.idempotencyKey

  let response: Response
  try {
    response = await fetch(`${API_BASE_URL}${path}`, {
      method,
      headers,
      body: options.body === undefined ? undefined : JSON.stringify(options.body),
      signal: controller.signal,
    })
  } catch (cause) {
    if (options.signal?.aborted) throw cause
    if (timedOut) {
      throw new ApiError(
        0,
        'timeout',
        'The server is taking too long to answer.',
      )
    }
    throw new ApiError(
      0,
      'network',
      'Cannot reach the server. Please check that the backend is running and that this computer is connected.',
    )
  } finally {
    clearTimeout(timer)
    options.signal?.removeEventListener('abort', onOuterAbort)
  }

  const text = await response.text()
  let payload: unknown
  try {
    payload = text ? JSON.parse(text) : undefined
  } catch {
    payload = undefined
  }

  if (!response.ok) throw toApiError(response.status, payload)
  return { data: payload as T, headers: response.headers }
}

const get = async <T>(path: string, signal?: AbortSignal) => (await request<T>('GET', path, { signal })).data

export interface AdmissionInput {
  name: string
  mobile: string
  branchId: number
  programId: number
  courseIds: number[]
  discountPercent: number
}

export interface PaymentInput {
  amount: number
  branchId: number
  /** ISO-8601 with offset. Omit to let the server use the current time. */
  receivedAt?: string
}

export interface StudentListParams {
  search: string
  page: number
  pageSize: number
}

export const api = {
  branches: {
    list: (signal?: AbortSignal) => get<Branch[]>('/branches', signal),
    create: async (name: string) => (await request<Branch>('POST', '/branches', { body: { name } })).data,
  },

  programs: {
    list: (signal?: AbortSignal) => get<Program[]>('/programs', signal),
    create: async (input: { name: string; courses: { name: string; fee: number }[] }) =>
      (await request<Program>('POST', '/programs', { body: input })).data,
    updateCourseFee: async (courseId: number, fee: number) =>
      (await request<Course>('PATCH', `/courses/${courseId}`, { body: { fee } })).data,
  },

  students: {
    list: async (params: StudentListParams, signal?: AbortSignal): Promise<Page<StudentSummary>> => {
      const query = new URLSearchParams({ page: String(params.page), pageSize: String(params.pageSize) })
      if (params.search) query.set('search', params.search)
      const { data, headers } = await request<StudentSummary[]>('GET', `/students?${query}`, { signal })
      const total = Number(headers.get('X-Total-Count'))
      return { items: data, totalCount: Number.isFinite(total) && total > 0 ? total : data.length }
    },
    get: (studentId: number, signal?: AbortSignal) => get<StudentDetail>(`/students/${studentId}`, signal),
    admit: async (input: AdmissionInput, idempotencyKey: string) =>
      (await request<StudentDetail>('POST', '/students', { body: input, idempotencyKey })).data,
  },

  payments: {
    receive: async (studentId: number, input: PaymentInput, idempotencyKey: string) =>
      (await request<PaymentReceipt>('POST', `/students/${studentId}/payments`, { body: input, idempotencyKey })).data,
    reverse: async (paymentId: number, input: { reason: string; branchId?: number }, idempotencyKey: string) =>
      (await request<ReversalResult>('POST', `/payments/${paymentId}/reversal`, { body: input, idempotencyKey })).data,
  },

  reports: {
    collections: (branchId: number, date: string, signal?: AbortSignal) =>
      get<CollectionReport>(`/branches/${branchId}/collections?date=${encodeURIComponent(date)}`, signal),
    due: (branchId: number, signal?: AbortSignal) => get<DueReport>(`/branches/${branchId}/due-report`, signal),
  },
}

/**
 * True when we cannot tell whether the server saved the action: it never answered, or it
 * answered with a 5xx. (A 4xx is a definite "no, nothing was saved".)
 */
export function isOutcomeUnknown(error: unknown): boolean {
  return !(error instanceof ApiError) || error.isUnreachable || error.status >= 500
}

/** Shown under an "outcome unknown" error on forms that send an Idempotency-Key. */
export const SAFE_RETRY_HINT = 'You can press the button again safely: the same action is never recorded twice.'

/** Turns anything that was thrown into a sentence that can be shown to the user. */
export function errorMessage(error: unknown): string {
  if (error instanceof ApiError) return error.message
  return 'Something unexpected happened. Please try again.'
}
