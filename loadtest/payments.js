// k6 load test: an admission-season rush at the payment counters.
//
//   k6 run loadtest/payments.js
//   k6 run -e BASE_URL=http://localhost:8080 -e STUDENTS=400 loadtest/payments.js
//
// It does not only measure speed. After the rush, teardown() re-reads everything through the
// API and counts every broken money rule in the `integrity_violations` metric, which has a
// threshold of zero. A fast run that loses a receipt number therefore FAILS.
//
// Phase 1 - a busy but realistic day (answers "how fast is a payment?"):
//   steady        payments ARRIVE at a fixed rate of 50 per second (3,000 per minute; the brief
//                 speaks of hundreds per minute) for 30 s, whatever the response time is.
//
// Phase 2 - saturation (answers "what is the ceiling, and does anything break there?"):
//   rush          40 cashiers who never pause: each sends the next payment the moment the previous
//                 one is answered. Latency here is queueing time and grows with the number of
//                 cashiers; the interesting figures are throughput and the audit.
//   hot_student   20 cashiers send 400 payments of 100 taka to the SAME student, whose due is
//                 10,000: exactly 100 may succeed, however the requests interleave.
//   reversals     payments are reversed from two places at the same instant: one wins, one gets 409.
//
// In both phases one payment in ten asks for far more than the due (must be refused with 422) and
// one in ten is a "double click" (the same Idempotency-Key sent twice at the same moment).

import { check } from 'k6'
import exec from 'k6/execution'
import http from 'k6/http'
import { Counter, Trend } from 'k6/metrics'

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8080'
const STUDENT_COUNT = Number(__ENV.STUDENTS || 800)
const STEADY_RATE = Number(__ENV.RATE || 50) // payments per second in phase 1
const DURATION = __ENV.DURATION || '40s' // length of phase 2
const JSON_HEADERS = { 'Content-Type': 'application/json' }

// 409 (already reversed) and 422 (more than the due) are correct answers here, not failures.
http.setResponseCallback(http.expectedStatuses(200, 201, 409, 422))

const paymentsAccepted = new Counter('payments_accepted')
const paymentsRefusedOverDue = new Counter('payments_refused_over_due')
const doubleClicksAbsorbed = new Counter('double_clicks_absorbed')
const reversalsDone = new Counter('reversals_done')
const reversalsRefusedAsDuplicate = new Counter('reversals_refused_as_duplicate')
const unexpectedResponses = new Counter('unexpected_responses')
const integrityViolations = new Counter('integrity_violations')
const paymentDuration = new Trend('payment_duration', true)

export const options = {
  scenarios: {
    steady: {
      executor: 'constant-arrival-rate',
      rate: STEADY_RATE,
      timeUnit: '1s',
      duration: '30s',
      preAllocatedVUs: 20,
      maxVUs: 200,
      exec: 'counterPayment',
    },
    rush: { executor: 'constant-vus', vus: 40, duration: DURATION, startTime: '35s', exec: 'counterPayment' },
    hot_student: { executor: 'shared-iterations', vus: 20, iterations: 400, maxDuration: '60s', startTime: '35s', exec: 'hotStudent' },
    reversals: { executor: 'constant-vus', vus: 6, duration: DURATION, startTime: '35s', exec: 'payThenReverseTwice' },
  },
  thresholds: {
    integrity_violations: ['count==0'],
    unexpected_responses: ['count==0'],
    http_req_failed: ['rate==0'],
    // The service level: at a realistic arrival rate a cashier gets the receipt almost at once,
    // and no arrival is dropped because the system could not keep up.
    'payment_duration{scenario:steady}': ['p(95)<200', 'p(99)<500'],
    dropped_iterations: ['count==0'],
    // Under saturation the waiting time is the queue itself, so these only have to stay sane.
    'payment_duration{scenario:rush}': ['p(95)<1500'],
    // 20 cashiers queue for ONE student row while the branch counters are saturated too. Nobody may
    // wait as long as the 10 s database lock timeout (that would be a 503, counted above as unexpected).
    'payment_duration{scenario:hot_student}': ['max<10000'],
    'payment_duration{scenario:reversals}': ['p(95)<1500'],
  },
  setupTimeout: '180s',
  teardownTimeout: '300s',
}

const post = (path, body, headers = {}) =>
  http.post(`${BASE_URL}${path}`, JSON.stringify(body), { headers: { ...JSON_HEADERS, ...headers } })

function uuid() {
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => {
    const r = (Math.random() * 16) | 0
    return (c === 'x' ? r : (r & 0x3) | 0x8).toString(16)
  })
}

export function setup() {
  const run = Date.now().toString().slice(-7)

  const branches = ['North', 'South'].map((name) => {
    const res = post('/branches', { name: `Load ${name} ${run}` })
    if (res.status !== 201) throw new Error(`Could not create a branch: ${res.status} ${res.body}`)
    return res.json()
  })

  const programRes = post('/programs', {
    name: `Load Test Program ${run}`,
    courses: [
      { name: 'Frontend', fee: 6000 },
      { name: 'Backend', fee: 4000 },
    ],
  })
  if (programRes.status !== 201) throw new Error(`Could not create the program: ${programRes.status} ${programRes.body}`)
  const program = programRes.json()
  const courseIds = program.courses.map((c) => c.id)

  const admit = (index, discountPercent) => {
    const res = post('/students', {
      name: `Load Student ${index}`,
      // 11 digits: 019 + 4 digits unique to this run + 4 digits unique to the student.
      mobile: `019${run.slice(-4)}${String(index).padStart(4, '0')}`,
      branchId: branches[index % 2].id,
      programId: program.id,
      courseIds,
      discountPercent,
    })
    if (res.status !== 201) throw new Error(`Could not admit a student: ${res.status} ${res.body}`)
    return res.json().id
  }

  const studentIds = []
  for (let i = 0; i < STUDENT_COUNT; i++) studentIds.push(admit(i, [0, 10, 12.5, 25][i % 4]))
  const hotStudentId = admit(9000, 0) // payable 10,000
  const reversalStudentIds = []
  for (let i = 0; i < 6; i++) reversalStudentIds.push(admit(9100 + i, 0))

  return { branches, studentIds, hotStudentId, reversalStudentIds }
}

function recordPayment(res) {
  paymentDuration.add(res.timings.duration)
  if (res.status === 201) paymentsAccepted.add(1)
  else if (res.status === 422) paymentsRefusedOverDue.add(1)
  else if (res.status !== 200) {
    unexpectedResponses.add(1)
    console.error(`Unexpected ${res.status} from POST payments: ${res.body}`)
  }
}

/** Ordinary counter work, including over-payment attempts and double clicks. */
export function counterPayment(data) {
  const studentId = data.studentIds[Math.floor(Math.random() * data.studentIds.length)]
  const branch = data.branches[Math.floor(Math.random() * data.branches.length)]
  // Instalments of 100-900 taka against payables of 7,500-10,000; one in ten is an over-payment attempt.
  const amount = Math.random() < 0.1 ? 50000 : 100 + Math.floor(Math.random() * 801)
  const body = { amount, branchId: branch.id }

  if (Math.random() < 0.1) {
    // A double click: the same request twice, at the same moment, with the same key.
    const key = uuid()
    const request = {
      method: 'POST',
      url: `${BASE_URL}/students/${studentId}/payments`,
      body: JSON.stringify(body),
      params: { headers: { ...JSON_HEADERS, 'Idempotency-Key': key } },
    }
    const [first, second] = http.batch([request, request])
    paymentDuration.add(Math.max(first.timings.duration, second.timings.duration))
    const statuses = [first.status, second.status].sort().join(',')
    const ok = check(null, {
      'double click is applied at most once': () => statuses === '200,201' || statuses === '422,422',
      'double click returns one receipt number': () => first.status === 422 || first.json('receiptNo') === second.json('receiptNo'),
    })
    if (!ok) {
      integrityViolations.add(1)
      console.error(`Double click went wrong: ${statuses} ${first.body} ${second.body}`)
    } else if (statuses === '200,201') {
      doubleClicksAbsorbed.add(1)
      paymentsAccepted.add(1)
    }
    return
  }

  recordPayment(post(`/students/${studentId}/payments`, body))
}

/** Twenty cashiers, one student, 100 taka each. */
export function hotStudent(data) {
  const branch = data.branches[exec.vu.idInTest % data.branches.length]
  recordPayment(post(`/students/${data.hotStudentId}/payments`, { amount: 100, branchId: branch.id }))
}

/** Take a payment, then reverse it from two places at once. */
export function payThenReverseTwice(data) {
  const studentId = data.reversalStudentIds[exec.vu.idInTest % data.reversalStudentIds.length]
  const branch = data.branches[exec.vu.idInTest % data.branches.length]

  const payment = post(`/students/${studentId}/payments`, { amount: 50, branchId: branch.id })
  recordPayment(payment)
  if (payment.status !== 201) return

  const reverse = (reason) => ({
    method: 'POST',
    url: `${BASE_URL}/payments/${payment.json('id')}/reversal`,
    body: JSON.stringify({ reason, branchId: branch.id }),
    params: { headers: JSON_HEADERS },
  })
  const [a, b] = http.batch([reverse('Load test: first cashier'), reverse('Load test: second cashier')])
  const statuses = [a.status, b.status].sort().join(',')

  if (check(null, { 'a payment is reversed exactly once': () => statuses === '201,409' })) {
    reversalsDone.add(1)
    reversalsRefusedAsDuplicate.add(1)
  } else {
    integrityViolations.add(1)
    console.error(`Reversal race went wrong: ${statuses} ${a.body} ${b.body}`)
  }
}

/** The audit: re-read everything and count every broken rule. */
export function teardown(data) {
  const violation = (message) => {
    integrityViolations.add(1)
    console.error(`INTEGRITY VIOLATION: ${message}`)
  }

  // Rule: per branch, receipt serials are 1..N with no gap and no duplicate.
  let totalReceipts = 0
  for (const branch of data.branches) {
    const report = http.get(`${BASE_URL}/branches/${branch.id}/collections`).json()
    const serials = report.payments.map((p) => Number(p.receiptNo.slice(3))).sort((x, y) => x - y)
    totalReceipts += serials.length

    if (!report.payments.every((p) => p.receiptNo.length === 10 && p.receiptNo.startsWith(branch.code))) {
      violation(`branch ${branch.code}: a receipt number is not 10 digits starting with the branch code`)
    }
    if (new Set(serials).size !== serials.length) violation(`branch ${branch.code}: duplicate receipt number`)
    if (serials.length > 0 && (serials[0] !== 1 || serials[serials.length - 1] !== serials.length)) {
      violation(`branch ${branch.code}: receipt numbers have a gap (${serials.length} receipts, highest serial ${serials[serials.length - 1]})`)
    }

    const collected = report.payments.reduce((sum, p) => sum + p.amount, 0)
    if (collected !== report.totalCollected) violation(`branch ${branch.code}: collection total does not match its lines`)
    console.log(`Branch ${branch.code}: ${serials.length} receipts, serials 1..${serials[serials.length - 1] || 0}, collected ${report.totalCollected}, reversed ${report.totalReversed}`)
  }

  // Rule: for every student, paid = sum of payments not reversed, and 0 <= paid <= payable.
  let fullyPaid = 0
  const everyone = [...data.studentIds, data.hotStudentId, ...data.reversalStudentIds]
  for (const id of everyone) {
    const s = http.get(`${BASE_URL}/students/${id}`).json()
    const ledger = s.payments.filter((p) => !p.isReversed).reduce((sum, p) => sum + p.amount, 0)
    if (ledger !== s.totalPaid) violation(`student ${id}: totalPaid ${s.totalPaid} but the ledger adds up to ${ledger}`)
    if (s.totalPaid > s.totalPayable || s.totalPaid < 0) violation(`student ${id}: over-collected (${s.totalPaid} of ${s.totalPayable})`)
    if (s.due !== s.totalPayable - s.totalPaid) violation(`student ${id}: due is wrong`)
    if (s.due === 0) fullyPaid++
  }

  const hot = http.get(`${BASE_URL}/students/${data.hotStudentId}`).json()
  console.log(`Hot student: ${hot.payments.length} payments, paid ${hot.totalPaid} of ${hot.totalPayable}`)
  console.log(`Audited ${everyone.length} students (${fullyPaid} fully paid) and ${totalReceipts} receipts`)
}
