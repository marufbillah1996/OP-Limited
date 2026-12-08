import { useQuery } from '@tanstack/react-query'
import { Banknote, Building2, CalendarDays, Printer, ReceiptText, Scale, Undo2 } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { Button } from '../components/ui/Button'
import { Card, CardHeader, PageHeader, StatCard } from '../components/ui/Card'
import { Alert, EmptyState, ErrorState, LoadingBlock, Spinner } from '../components/ui/Feedback'
import { Field, Input, Select } from '../components/ui/Form'
import { Table, Td, Th } from '../components/ui/Table'
import { useBranch } from '../context/BranchContext'
import { api } from '../lib/api'
import { formatCalendarDate, formatDateTime, formatMoney, formatTime, todayInDhaka } from '../lib/format'
import { queryKeys } from '../lib/queryKeys'

const DATE_PATTERN = /^\d{4}-\d{2}-\d{2}$/

export function CollectionsPage() {
  const { branches, branch: myBranch, isLoading: branchesLoading } = useBranch()

  // Starts on the cashier's own branch and today's Bangladesh date; both can be changed.
  const [pickedBranchId, setPickedBranchId] = useState<number | null>(null)
  const [date, setDate] = useState(() => todayInDhaka())

  const branchId = pickedBranchId ?? myBranch?.id ?? null
  const branch = branches.find((b) => b.id === branchId) ?? null
  const dateIsValid = DATE_PATTERN.test(date)
  const today = todayInDhaka()

  const query = useQuery({
    queryKey: queryKeys.collections(branchId ?? 0, date),
    queryFn: ({ signal }) => api.reports.collections(branchId!, date, signal),
    enabled: branchId !== null && dateIsValid,
  })

  const report = query.data

  return (
    <>
      <PageHeader
        title="Daily collection"
        description="Match the cash in the drawer against what was received and reversed on a day."
        actions={
          report && (
            <Button variant="secondary" onClick={() => window.print()} icon={<Printer className="size-4" aria-hidden />}>
              Print report
            </Button>
          )
        }
      />

      <Card className="no-print mb-6">
        <div className="grid gap-4 p-5 sm:grid-cols-[minmax(0,1fr)_220px_auto] sm:items-end">
          <Field label="Branch">
            {(control) => (
              <Select
                {...control}
                value={branchId ?? ''}
                disabled={branchesLoading || branches.length === 0}
                onChange={(event) => setPickedBranchId(event.target.value === '' ? null : Number(event.target.value))}
              >
                <option value="">{branches.length === 0 ? 'No branches yet' : 'Select a branch...'}</option>
                {branches.map((b) => (
                  <option key={b.id} value={b.id}>
                    {b.name} ({b.code})
                  </option>
                ))}
              </Select>
            )}
          </Field>
          <Field label="Date (Bangladesh)">
            {(control) => <Input {...control} type="date" value={date} max={today} onChange={(event) => setDate(event.target.value)} />}
          </Field>
          <Button variant="secondary" onClick={() => setDate(today)} disabled={date === today} icon={<CalendarDays className="size-4" aria-hidden />}>
            Today
          </Button>
        </div>
      </Card>

      {branchId === null ? (
        <Card>
          <EmptyState icon={<Building2 className="size-6" aria-hidden />} title="Select a branch">
            Choose a branch above to see its collection for the day.
          </EmptyState>
        </Card>
      ) : !dateIsValid ? (
        <Card>
          <EmptyState icon={<CalendarDays className="size-6" aria-hidden />} title="Choose a date">
            Pick the day you want to reconcile.
          </EmptyState>
        </Card>
      ) : query.isPending ? (
        <Card>
          <LoadingBlock label="Loading the collection report..." />
        </Card>
      ) : query.isError ? (
        <Card>
          <ErrorState error={query.error} what="the collection report" onRetry={() => void query.refetch()} retrying={query.isFetching} />
        </Card>
      ) : (
        report && (
          <div className="print-area space-y-6">
            <div className="flex flex-wrap items-baseline justify-between gap-2">
              <h2 className="text-lg font-semibold text-slate-900">
                {report.branchName} <span className="font-normal text-slate-500">· branch {report.branchCode}</span>
              </h2>
              <p className="flex items-center gap-2 text-sm font-medium text-slate-600">
                {query.isFetching && <Spinner className="no-print size-4" />}
                {formatCalendarDate(report.date)}
                {report.date === today && <span className="rounded-full bg-brand-50 px-2 py-0.5 text-xs font-semibold text-brand-700">Today</span>}
              </p>
            </div>

            <div className="grid gap-4 sm:grid-cols-3">
              <StatCard
                label="Received"
                value={formatMoney(report.totalCollected)}
                hint={`${report.paymentCount} payment${report.paymentCount === 1 ? '' : 's'}`}
                icon={<Banknote className="size-4.5" aria-hidden />}
                tone="success"
              />
              <StatCard
                label="Reversed"
                value={report.totalReversed === 0 ? formatMoney(0) : `-${formatMoney(report.totalReversed)}`}
                hint={`${report.reversalCount} reversal${report.reversalCount === 1 ? '' : 's'}`}
                icon={<Undo2 className="size-4.5" aria-hidden />}
                tone={report.totalReversed === 0 ? 'neutral' : 'danger'}
              />
              <StatCard
                label="Net collection"
                value={formatMoney(report.netCollection)}
                hint="Received minus reversed"
                icon={<Scale className="size-4.5" aria-hidden />}
                tone="brand"
                emphasis
              />
            </div>

            {report.date === today && (
              <Alert tone="info" className="no-print">
                Today is still open: this report changes as payments are received. Days are counted in Bangladesh time, midnight to
                midnight.
              </Alert>
            )}

            <Card>
              <CardHeader
                title="Payments received"
                description="Counted on the day the money was received."
                icon={<Banknote className="size-4.5" aria-hidden />}
              />
              {report.payments.length === 0 ? (
                <EmptyState icon={<ReceiptText className="size-6" aria-hidden />} title="No payments on this day">
                  {branch?.name ?? 'This branch'} did not receive any payment on {formatCalendarDate(report.date)}.
                </EmptyState>
              ) : (
                <Table>
                  <thead>
                    <tr>
                      <Th>Receipt no.</Th>
                      <Th>Time</Th>
                      <Th>Student</Th>
                      <Th numeric>Amount</Th>
                    </tr>
                  </thead>
                  <tbody>
                    {report.payments.map((payment) => (
                      <tr key={payment.paymentId}>
                        <Td className="font-mono text-[13px] font-semibold tracking-wider text-slate-800">{payment.receiptNo}</Td>
                        <Td className="whitespace-nowrap text-slate-600">{formatTime(payment.receivedAt)}</Td>
                        <Td>
                          <Link to={`/students/${payment.studentId}`} className="font-medium text-slate-900 hover:text-brand-700">
                            {payment.studentName}
                          </Link>
                          <span className="tabular ml-2 text-[13px] text-slate-500">{payment.studentMobile}</span>
                        </Td>
                        <Td numeric className="font-semibold text-slate-900">
                          {formatMoney(payment.amount)}
                        </Td>
                      </tr>
                    ))}
                  </tbody>
                  <tfoot>
                    <tr className="bg-slate-50/70">
                      <Td colSpan={3} className="border-b-0 font-semibold text-slate-900">
                        Total received
                      </Td>
                      <Td numeric className="border-b-0 font-semibold text-slate-900">
                        {formatMoney(report.totalCollected)}
                      </Td>
                    </tr>
                  </tfoot>
                </Table>
              )}
            </Card>

            <Card>
              <CardHeader
                title="Reversals"
                description="Counted on the day the reversal was made, at the branch of the original payment."
                icon={<Undo2 className="size-4.5" aria-hidden />}
              />
              {report.reversals.length === 0 ? (
                <p className="px-5 py-8 text-center text-sm text-slate-500">No payments were reversed on this day.</p>
              ) : (
                <Table>
                  <thead>
                    <tr>
                      <Th>Receipt no.</Th>
                      <Th>Reversed at</Th>
                      <Th>Student</Th>
                      <Th>Reason</Th>
                      <Th numeric>Amount</Th>
                    </tr>
                  </thead>
                  <tbody>
                    {report.reversals.map((reversal) => (
                      <tr key={reversal.reversalId}>
                        <Td className="font-mono text-[13px] font-semibold tracking-wider text-slate-800">{reversal.receiptNo}</Td>
                        <Td className="whitespace-nowrap text-slate-600">
                          {formatTime(reversal.reversedAt)}
                          <span className="block text-[13px] text-slate-400">paid {formatDateTime(reversal.paymentReceivedAt)}</span>
                        </Td>
                        <Td>
                          <Link to={`/students/${reversal.studentId}`} className="font-medium text-slate-900 hover:text-brand-700">
                            {reversal.studentName}
                          </Link>
                        </Td>
                        <Td className="max-w-72 break-words text-slate-600">{reversal.reason}</Td>
                        <Td numeric className="font-semibold text-rose-600">
                          -{formatMoney(reversal.amount)}
                        </Td>
                      </tr>
                    ))}
                  </tbody>
                  <tfoot>
                    <tr className="bg-slate-50/70">
                      <Td colSpan={4} className="border-b-0 font-semibold text-slate-900">
                        Total reversed
                      </Td>
                      <Td numeric className="border-b-0 font-semibold text-rose-600">
                        -{formatMoney(report.totalReversed)}
                      </Td>
                    </tr>
                  </tfoot>
                </Table>
              )}
            </Card>
          </div>
        )
      )}
    </>
  )
}
