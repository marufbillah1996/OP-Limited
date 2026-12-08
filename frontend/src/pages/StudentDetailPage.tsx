import { useQuery, useQueryClient } from '@tanstack/react-query'
import {
  ArrowLeft,
  BadgePercent,
  Banknote,
  BookOpen,
  Building2,
  CircleCheck,
  HandCoins,
  History,
  Phone,
  ReceiptText,
  Undo2,
  Wallet,
} from 'lucide-react'
import { useCallback, useState } from 'react'
import type { FormEvent } from 'react'
import { Link, useParams } from 'react-router-dom'
import { ReceiptModal } from '../components/ReceiptModal'
import type { ReceiptData } from '../components/ReceiptModal'
import { ReversePaymentModal } from '../components/ReversePaymentModal'
import { Button } from '../components/ui/Button'
import { Card, CardHeader, StatCard } from '../components/ui/Card'
import { Alert, Badge, EmptyState, ErrorState, Skeleton } from '../components/ui/Feedback'
import { Field, Input } from '../components/ui/Form'
import { Table, Td, Th } from '../components/ui/Table'
import { useBranch } from '../context/BranchContext'
import { useToast } from '../context/ToastContext'
import { useGuardedSubmit } from '../hooks/useGuardedSubmit'
import { ApiError, SAFE_RETRY_HINT, api, errorMessage, isOutcomeUnknown } from '../lib/api'
import type { PaymentInput } from '../lib/api'
import { cn } from '../lib/cn'
import { dhakaInputToIso, formatDate, formatDateTime, formatMoney, formatPercent, initials, nowInDhakaInput } from '../lib/format'
import { queryKeys } from '../lib/queryKeys'
import type { Payment, PaymentReceipt, StudentDetail } from '../lib/types'

export function StudentDetailPage() {
  const { studentId: studentIdParam } = useParams()
  const studentId = Number(studentIdParam)
  const validId = Number.isInteger(studentId) && studentId > 0

  const queryClient = useQueryClient()
  const toast = useToast()

  const query = useQuery({
    queryKey: queryKeys.student(studentId),
    queryFn: ({ signal }) => api.students.get(studentId, signal),
    enabled: validId,
  })

  const [receipt, setReceipt] = useState<{ data: ReceiptData; justReceived: boolean } | null>(null)
  const [reversing, setReversing] = useState<Payment | null>(null)

  /** Money moved: everything that shows dues or collections must be re-read from the server. */
  const refreshEverything = useCallback(() => {
    void queryClient.invalidateQueries({ queryKey: queryKeys.students })
    void queryClient.invalidateQueries({ queryKey: queryKeys.allCollections })
    void queryClient.invalidateQueries({ queryKey: queryKeys.allDueReports })
  }, [queryClient])

  const backLink = (
    <Link to="/students" className="mb-4 inline-flex items-center gap-1.5 text-sm font-medium text-slate-600 hover:text-brand-700">
      <ArrowLeft className="size-4" aria-hidden />
      All students
    </Link>
  )

  if (!validId) {
    return (
      <>
        {backLink}
        <Card>
          <EmptyState icon={<ReceiptText className="size-6" aria-hidden />} title="This student link is not valid">
            Go back to the student list and open the student from there.
          </EmptyState>
        </Card>
      </>
    )
  }

  if (query.isPending) {
    return (
      <>
        {backLink}
        <div className="space-y-6" role="status" aria-label="Loading student">
          <Skeleton className="h-24 w-full rounded-xl" />
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            {Array.from({ length: 4 }, (_, i) => (
              <Skeleton key={i} className="h-28 rounded-xl" />
            ))}
          </div>
          <Skeleton className="h-72 w-full rounded-xl" />
        </div>
      </>
    )
  }

  if (query.isError) {
    const notFound = query.error instanceof ApiError && query.error.status === 404
    return (
      <>
        {backLink}
        <Card>
          {notFound ? (
            <EmptyState icon={<ReceiptText className="size-6" aria-hidden />} title={`Student #${studentId} was not found`}>
              The student may have been opened from an old link. Go back to the list and search again.
            </EmptyState>
          ) : (
            <ErrorState error={query.error} what="this student" onRetry={() => void query.refetch()} retrying={query.isFetching} />
          )}
        </Card>
      </>
    )
  }

  const student = query.data
  const paidPercent = student.totalPayable === 0 ? 100 : Math.round((student.totalPaid / student.totalPayable) * 100)

  const receiptFor = (payment: Payment): ReceiptData => ({
    receiptNo: payment.receiptNo,
    amount: payment.amount,
    receivedAt: payment.receivedAt,
    branchName: payment.branchName,
    studentId: student.id,
    studentName: student.name,
    studentMobile: student.mobile,
    programName: student.programName,
    reversal: payment.reversal,
  })

  const onReceived = (saved: PaymentReceipt) => {
    refreshEverything()
    // No toast here: the receipt dialog that opens is the confirmation.
    setReceipt({
      justReceived: true,
      data: {
        receiptNo: saved.receiptNo,
        amount: saved.amount,
        receivedAt: saved.receivedAt,
        branchName: saved.branchName,
        studentId: student.id,
        studentName: student.name,
        studentMobile: student.mobile,
        programName: student.programName,
        dueAfter: saved.due,
      },
    })
  }

  return (
    <>
      {backLink}

      {/* Identity */}
      <Card className="mb-6">
        <div className="flex flex-wrap items-center gap-4 p-5">
          <span className="flex size-14 shrink-0 items-center justify-center rounded-full bg-brand-100 text-lg font-semibold text-brand-700">
            {initials(student.name)}
          </span>
          <div className="min-w-0 flex-1">
            <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
              <h1 className="truncate text-xl font-semibold tracking-tight text-slate-900">{student.name}</h1>
              <Badge tone="neutral">Student #{student.id}</Badge>
              {student.due === 0 ? <Badge tone="success">Fully paid</Badge> : <Badge tone="warning">Due {formatMoney(student.due)}</Badge>}
            </div>
            <div className="mt-1.5 flex flex-wrap items-center gap-x-5 gap-y-1 text-sm text-slate-600">
              <span className="tabular inline-flex items-center gap-1.5">
                <Phone className="size-3.5 text-slate-400" aria-hidden />
                {student.mobile}
              </span>
              <span className="inline-flex items-center gap-1.5">
                <BookOpen className="size-3.5 text-slate-400" aria-hidden />
                {student.programName}
              </span>
              <span className="inline-flex items-center gap-1.5">
                <Building2 className="size-3.5 text-slate-400" aria-hidden />
                {student.branchName} · admitted {formatDate(student.enrolledAt)}
              </span>
            </div>
          </div>
        </div>
      </Card>

      {/* Totals */}
      <div className="mb-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <StatCard
          label="Total fee"
          value={formatMoney(student.totalFee)}
          hint={
            student.totalDiscount > 0
              ? `Discount ${formatPercent(student.discountPercent)} = -${formatMoney(student.totalDiscount)}`
              : 'No discount'
          }
          icon={<BadgePercent className="size-4.5" aria-hidden />}
        />
        <StatCard label="Payable" value={formatMoney(student.totalPayable)} hint="Fee after discount" icon={<Wallet className="size-4.5" aria-hidden />} tone="brand" />
        <StatCard
          label="Total paid"
          value={formatMoney(student.totalPaid)}
          hint={
            <span className="flex items-center gap-2">
              <span className="h-1.5 flex-1 overflow-hidden rounded-full bg-slate-100" aria-hidden>
                <span className="block h-full rounded-full bg-emerald-500 transition-all" style={{ width: `${paidPercent}%` }} />
              </span>
              <span className="tabular">{paidPercent}%</span>
            </span>
          }
          icon={<Banknote className="size-4.5" aria-hidden />}
          tone="success"
        />
        <StatCard
          label="Due"
          value={formatMoney(student.due)}
          hint={student.due === 0 ? 'Nothing left to pay' : 'Still to be collected'}
          icon={<HandCoins className="size-4.5" aria-hidden />}
          tone={student.due === 0 ? 'success' : 'danger'}
          emphasis
        />
      </div>

      <div className="grid items-start gap-6 lg:grid-cols-[minmax(0,1fr)_360px]">
        <div className="min-w-0 space-y-6">
          {/* Courses */}
          <Card>
            <CardHeader title="Courses" description="Fees as fixed on the day of admission." icon={<BookOpen className="size-4.5" aria-hidden />} />
            <Table>
              <thead>
                <tr>
                  <Th>Course</Th>
                  <Th numeric>Fee</Th>
                  <Th numeric>Discount</Th>
                  <Th numeric>Payable</Th>
                </tr>
              </thead>
              <tbody>
                {student.courses.map((course) => (
                  <tr key={course.courseId}>
                    <Td className="font-medium text-slate-800">{course.courseName}</Td>
                    <Td numeric>{formatMoney(course.fee)}</Td>
                    <Td numeric className="text-emerald-700">
                      {course.discount > 0 ? `-${formatMoney(course.discount)}` : formatMoney(0)}
                    </Td>
                    <Td numeric className="font-semibold text-slate-900">
                      {formatMoney(course.payable)}
                    </Td>
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr className="bg-slate-50/70">
                  <Td className="border-b-0 font-semibold text-slate-900">Total</Td>
                  <Td numeric className="border-b-0 font-semibold">
                    {formatMoney(student.totalFee)}
                  </Td>
                  <Td numeric className="border-b-0 font-semibold text-emerald-700">
                    {student.totalDiscount > 0 ? `-${formatMoney(student.totalDiscount)}` : formatMoney(0)}
                  </Td>
                  <Td numeric className="border-b-0 font-semibold text-slate-900">
                    {formatMoney(student.totalPayable)}
                  </Td>
                </tr>
              </tfoot>
            </Table>
          </Card>

          {/* Payments and reversals */}
          <Card>
            <CardHeader
              title="Payments and reversals"
              description="Nothing is ever deleted. A wrong payment is reversed and stays in the list."
              icon={<History className="size-4.5" aria-hidden />}
            />
            {student.payments.length === 0 ? (
              <EmptyState icon={<ReceiptText className="size-6" aria-hidden />} title="No payments yet">
                Payments received from this student will be listed here with their receipt numbers.
              </EmptyState>
            ) : (
              <Table>
                <thead>
                  <tr>
                    <Th>Receipt no.</Th>
                    <Th>Received</Th>
                    <Th numeric>Amount</Th>
                    <Th>Status</Th>
                    <Th>
                      <span className="sr-only">Actions</span>
                    </Th>
                  </tr>
                </thead>
                <tbody>
                  {student.payments.map((payment) => (
                    <tr key={payment.id} className={cn(payment.isReversed && 'bg-rose-50/30')}>
                      <Td>
                        <button
                          type="button"
                          onClick={() => setReceipt({ data: receiptFor(payment), justReceived: false })}
                          className="font-mono text-[13px] font-semibold tracking-wider text-brand-700 hover:underline"
                          title="View receipt"
                        >
                          {payment.receiptNo}
                        </button>
                      </Td>
                      <Td>
                        <div className="whitespace-nowrap text-slate-800">{formatDateTime(payment.receivedAt)}</div>
                        <div className="text-[13px] text-slate-500">{payment.branchName}</div>
                      </Td>
                      <Td numeric className={cn('font-semibold', payment.isReversed ? 'text-slate-400 line-through' : 'text-slate-900')}>
                        {formatMoney(payment.amount)}
                      </Td>
                      <Td className="max-w-64">
                        {payment.reversal ? (
                          <div>
                            <Badge tone="danger">
                              <Undo2 className="size-3" aria-hidden />
                              Reversed
                            </Badge>
                            <p className="mt-1 text-[13px] leading-snug text-slate-600">
                              {formatDateTime(payment.reversal.reversedAt)}
                              {payment.reversal.reversedByBranchName && ` · ${payment.reversal.reversedByBranchName}`}
                            </p>
                            <p className="text-[13px] leading-snug break-words text-slate-500">Reason: {payment.reversal.reason}</p>
                          </div>
                        ) : (
                          <Badge tone="success">
                            <CircleCheck className="size-3" aria-hidden />
                            Received
                          </Badge>
                        )}
                      </Td>
                      <Td className="text-right">
                        {!payment.isReversed && (
                          <Button
                            size="sm"
                            variant="secondary"
                            onClick={() => setReversing(payment)}
                            icon={<Undo2 className="size-3.5" aria-hidden />}
                            className="text-rose-700 hover:border-rose-300 hover:bg-rose-50"
                          >
                            Reverse
                          </Button>
                        )}
                      </Td>
                    </tr>
                  ))}
                </tbody>
              </Table>
            )}
          </Card>
        </div>

        <ReceivePaymentCard student={student} onReceived={onReceived} onStale={() => void query.refetch()} />
      </div>

      <ReceiptModal receipt={receipt?.data ?? null} justReceived={receipt?.justReceived} onClose={() => setReceipt(null)} />

      {reversing && (
        <ReversePaymentModal
          key={reversing.id}
          payment={reversing}
          studentName={student.name}
          onClose={() => setReversing(null)}
          onStale={() => void query.refetch()}
          onReversed={(result) => {
            setReversing(null)
            refreshEverything()
            toast.success('Payment reversed', `Receipt ${result.receiptNo} · ${formatMoney(result.amount)} is back in the due`)
          }}
        />
      )}
    </>
  )
}

interface ReceivePaymentCardProps {
  student: StudentDetail
  onReceived: (receipt: PaymentReceipt) => void
  onStale: () => void
}

/** The "take money" form. */
function ReceivePaymentCard({ student, onReceived, onStale }: ReceivePaymentCardProps) {
  const { branch } = useBranch()
  const [amountText, setAmountText] = useState('')
  const [earlier, setEarlier] = useState(false)
  const [receivedAtText, setReceivedAtText] = useState('')
  const [errors, setErrors] = useState<{ amount?: string; receivedAt?: string }>({})
  const [formError, setFormError] = useState<string | null>(null)
  const [unconfirmed, setUnconfirmed] = useState(false)

  const receive = useCallback((input: PaymentInput, key: string) => api.payments.receive(student.id, input, key), [student.id])
  const { submit, pending } = useGuardedSubmit(receive)

  const amount = amountText === '' ? null : Number(amountText)

  const onSubmit = async (event: FormEvent) => {
    event.preventDefault()
    setFormError(null)

    const found: typeof errors = {}
    if (amount === null) found.amount = 'Enter the amount received.'
    else if (!Number.isSafeInteger(amount) || amount <= 0) found.amount = 'Amount must be a whole number of taka greater than zero.'
    else if (amount > student.due) found.amount = `Amount cannot be more than the due of ${formatMoney(student.due)}.`

    if (earlier) {
      if (receivedAtText === '') found.receivedAt = 'Enter when the money was received, or untick the box.'
      else if (receivedAtText > nowInDhakaInput()) found.receivedAt = 'This time is in the future. It cannot be later than now (Bangladesh time).'
    }

    setErrors(found)
    if (Object.keys(found).length > 0 || amount === null) return

    if (!branch) {
      setFormError('Select your branch from the dropdown at the top of the page. The payment is recorded in that branch’s name.')
      return
    }

    try {
      const saved = await submit({
        amount,
        branchId: branch.id,
        receivedAt: earlier ? dhakaInputToIso(receivedAtText) : undefined,
      })
      if (!saved) return // ignored second click

      setAmountText('')
      setEarlier(false)
      setReceivedAtText('')
      onReceived(saved)
    } catch (error) {
      if (error instanceof ApiError) {
        setErrors({ amount: error.field('amount'), receivedAt: error.field('receivedAt') })
      }
      setFormError(errorMessage(error))
      setUnconfirmed(isOutcomeUnknown(error))
      // Another cashier may have just taken a payment (the due changed), or we do not know whether
      // this one was saved (no answer from the server). Either way: show what the server has now.
      if (!(error instanceof ApiError) || error.status !== 400) onStale()
    }
  }

  if (student.due === 0) {
    return (
      <Card className="order-first lg:sticky lg:top-24 lg:order-none">
        <CardHeader title="Receive payment" icon={<HandCoins className="size-4.5" aria-hidden />} />
        <div className="flex flex-col items-center px-6 py-10 text-center">
          <span className="flex size-12 items-center justify-center rounded-full bg-emerald-50 text-emerald-600">
            <CircleCheck className="size-6" aria-hidden />
          </span>
          <p className="mt-3 text-base font-semibold text-slate-900">Fully paid</p>
          <p className="mt-1 text-sm text-slate-600">This student has no due, so no payment can be received.</p>
        </div>
      </Card>
    )
  }

  return (
    <Card className="order-first lg:sticky lg:top-24 lg:order-none">
      <CardHeader title="Receive payment" description={`Current due ${formatMoney(student.due)}`} icon={<HandCoins className="size-4.5" aria-hidden />} />
      <form onSubmit={onSubmit} noValidate className="space-y-4 p-5">
        <div className={cn('flex items-center gap-2.5 rounded-lg border px-3 py-2.5 text-sm', branch ? 'border-slate-200 bg-slate-50' : 'border-amber-300 bg-amber-50')}>
          <Building2 className={cn('size-4 shrink-0', branch ? 'text-brand-600' : 'text-amber-600')} aria-hidden />
          {branch ? (
            <span className="text-slate-600">
              Receiving at <span className="font-semibold text-slate-900">{branch.name}</span>
            </span>
          ) : (
            <span className="text-amber-900">Select your branch at the top of the page.</span>
          )}
        </div>

        <Field label="Amount" error={errors.amount}>
          {(control) => (
            <Input
              {...control}
              value={amountText}
              onChange={(event) => {
                // Whole taka only: anything that is not a digit is dropped as it is typed.
                setAmountText(event.target.value.replace(/\D/g, '').replace(/^0+(?=\d)/, '').slice(0, 10))
                if (errors.amount) setErrors((current) => ({ ...current, amount: undefined }))
              }}
              inputMode="numeric"
              autoComplete="off"
              placeholder="0"
              prefix="৳"
              disabled={pending}
              className="tabular h-12 text-lg font-semibold"
            />
          )}
        </Field>

        <div className="flex flex-wrap gap-2">
          <button
            type="button"
            disabled={pending}
            onClick={() => {
              setAmountText(String(student.due))
              setErrors((current) => ({ ...current, amount: undefined }))
            }}
            className="rounded-full border border-brand-200 bg-brand-50 px-3 py-1 text-xs font-semibold text-brand-700 transition hover:bg-brand-100 disabled:opacity-50"
          >
            Full due · {formatMoney(student.due)}
          </button>
          {student.due >= 2 && (
            <button
              type="button"
              disabled={pending}
              onClick={() => {
                setAmountText(String(Math.floor(student.due / 2)))
                setErrors((current) => ({ ...current, amount: undefined }))
              }}
              className="rounded-full border border-slate-200 bg-white px-3 py-1 text-xs font-semibold text-slate-600 transition hover:bg-slate-50 disabled:opacity-50"
            >
              Half · {formatMoney(Math.floor(student.due / 2))}
            </button>
          )}
        </div>

        <div className="rounded-lg border border-slate-200">
          <label className="flex cursor-pointer items-start gap-3 px-3 py-2.5">
            <input
              type="checkbox"
              checked={earlier}
              disabled={pending}
              onChange={(event) => {
                setEarlier(event.target.checked)
                setErrors((current) => ({ ...current, receivedAt: undefined }))
                if (event.target.checked && receivedAtText === '') setReceivedAtText(nowInDhakaInput())
              }}
              className="mt-0.5 size-4 rounded border-slate-300 accent-brand-600"
            />
            <span className="text-sm">
              <span className="font-medium text-slate-800">The money was received earlier</span>
              <span className="block text-[13px] text-slate-500">Leave unticked to use the current time.</span>
            </span>
          </label>
          {earlier && (
            <div className="border-t border-slate-200 px-3 py-3">
              <Field label="Received at" error={errors.receivedAt} hint="Bangladesh time (GMT+6). Cannot be in the future.">
                {(control) => (
                  <Input
                    {...control}
                    type="datetime-local"
                    value={receivedAtText}
                    max={nowInDhakaInput()}
                    disabled={pending}
                    onChange={(event) => {
                      setReceivedAtText(event.target.value)
                      if (errors.receivedAt) setErrors((current) => ({ ...current, receivedAt: undefined }))
                    }}
                  />
                )}
              </Field>
            </div>
          )}
        </div>

        {formError && (
          <Alert tone="danger" title={unconfirmed ? 'The payment could not be confirmed' : 'The payment was not received'}>
            {formError}
            {unconfirmed && <span className="mt-1 block">{SAFE_RETRY_HINT}</span>}
          </Alert>
        )}

        <Button type="submit" variant="success" size="lg" className="w-full" loading={pending} icon={<HandCoins className="size-4.5" aria-hidden />}>
          {pending ? 'Saving...' : amount ? `Receive ${formatMoney(amount)}` : 'Receive payment'}
        </Button>
      </form>
    </Card>
  )
}
