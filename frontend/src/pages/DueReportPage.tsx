import { useQuery } from '@tanstack/react-query'
import { Banknote, Building2, ChartPie, HandCoins, Users, Wallet } from 'lucide-react'
import { useState } from 'react'
import { Card, CardHeader, PageHeader, StatCard } from '../components/ui/Card'
import { EmptyState, ErrorState, LoadingBlock } from '../components/ui/Feedback'
import { Field, Select } from '../components/ui/Form'
import { Table, Td, Th } from '../components/ui/Table'
import { useBranch } from '../context/BranchContext'
import { api } from '../lib/api'
import { formatMoney, formatNumber } from '../lib/format'
import { queryKeys } from '../lib/queryKeys'

export function DueReportPage() {
  const { branches, branch: myBranch, isLoading: branchesLoading } = useBranch()
  const [pickedBranchId, setPickedBranchId] = useState<number | null>(null)
  const branchId = pickedBranchId ?? myBranch?.id ?? null

  const query = useQuery({
    queryKey: queryKeys.dueReport(branchId ?? 0),
    queryFn: ({ signal }) => api.reports.due(branchId!, signal),
    enabled: branchId !== null,
  })

  const report = query.data

  return (
    <>
      <PageHeader title="Due report" description="How much the students admitted at a branch still owe, program by program." />

      <Card className="mb-6">
        <div className="max-w-md p-5">
          <Field label="Branch" hint="Students are counted at the branch where they were admitted.">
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
        </div>
      </Card>

      {branchId === null ? (
        <Card>
          <EmptyState icon={<Building2 className="size-6" aria-hidden />} title="Select a branch">
            Choose a branch above to see its outstanding dues.
          </EmptyState>
        </Card>
      ) : query.isPending ? (
        <Card>
          <LoadingBlock label="Loading the due report..." />
        </Card>
      ) : query.isError ? (
        <Card>
          <ErrorState error={query.error} what="the due report" onRetry={() => void query.refetch()} retrying={query.isFetching} />
        </Card>
      ) : (
        report && (
          <div className="space-y-6">
            <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
              <StatCard
                label="Students"
                value={formatNumber(report.studentCount)}
                hint={`${formatNumber(report.studentsWithDue)} still owe money`}
                icon={<Users className="size-4.5" aria-hidden />}
              />
              <StatCard label="Total payable" value={formatMoney(report.totalPayable)} icon={<Wallet className="size-4.5" aria-hidden />} tone="brand" />
              <StatCard label="Total paid" value={formatMoney(report.totalPaid)} icon={<Banknote className="size-4.5" aria-hidden />} tone="success" />
              <StatCard
                label="Total due"
                value={formatMoney(report.totalDue)}
                hint="Still to be collected"
                icon={<HandCoins className="size-4.5" aria-hidden />}
                tone={report.totalDue === 0 ? 'success' : 'danger'}
                emphasis
              />
            </div>

            <Card>
              <CardHeader title={`Dues by program · ${report.branchName}`} icon={<ChartPie className="size-4.5" aria-hidden />} />
              {report.programs.length === 0 ? (
                <EmptyState icon={<Users className="size-6" aria-hidden />} title="No students admitted at this branch yet">
                  Once students are admitted here, their dues are summarised by program.
                </EmptyState>
              ) : (
                <Table>
                  <thead>
                    <tr>
                      <Th>Program</Th>
                      <Th numeric>Students</Th>
                      <Th numeric>Payable</Th>
                      <Th numeric>Paid</Th>
                      <Th className="w-48">Collected</Th>
                      <Th numeric>Due</Th>
                    </tr>
                  </thead>
                  <tbody>
                    {report.programs.map((program) => {
                      const percent = program.totalPayable === 0 ? 100 : Math.round((program.totalPaid / program.totalPayable) * 100)
                      return (
                        <tr key={program.programId}>
                          <Td>
                            <div className="font-medium text-slate-900">{program.programName}</div>
                            <div className="text-[13px] text-slate-500">
                              {program.studentsWithDue} of {program.studentCount} with due
                            </div>
                          </Td>
                          <Td numeric>{formatNumber(program.studentCount)}</Td>
                          <Td numeric>{formatMoney(program.totalPayable)}</Td>
                          <Td numeric className="text-emerald-700">
                            {formatMoney(program.totalPaid)}
                          </Td>
                          <Td>
                            <div className="flex items-center gap-2">
                              <span className="h-2 flex-1 overflow-hidden rounded-full bg-slate-100" aria-hidden>
                                <span className="block h-full rounded-full bg-emerald-500" style={{ width: `${percent}%` }} />
                              </span>
                              <span className="tabular w-9 text-right text-[13px] text-slate-600">{percent}%</span>
                            </div>
                          </Td>
                          <Td numeric className={program.totalDue === 0 ? 'font-semibold text-emerald-700' : 'font-semibold text-rose-600'}>
                            {formatMoney(program.totalDue)}
                          </Td>
                        </tr>
                      )
                    })}
                  </tbody>
                  <tfoot>
                    <tr className="bg-slate-50/70">
                      <Td className="border-b-0 font-semibold text-slate-900">All programs</Td>
                      <Td numeric className="border-b-0 font-semibold">
                        {formatNumber(report.studentCount)}
                      </Td>
                      <Td numeric className="border-b-0 font-semibold">
                        {formatMoney(report.totalPayable)}
                      </Td>
                      <Td numeric className="border-b-0 font-semibold text-emerald-700">
                        {formatMoney(report.totalPaid)}
                      </Td>
                      <Td className="border-b-0" />
                      <Td numeric className="border-b-0 font-semibold text-rose-600">
                        {formatMoney(report.totalDue)}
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
