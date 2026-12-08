import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { ChevronLeft, ChevronRight, Search, UserPlus, Users, X } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { Button } from '../components/ui/Button'
import { Card, PageHeader } from '../components/ui/Card'
import { Badge, EmptyState, ErrorState, Skeleton, Spinner } from '../components/ui/Feedback'
import { Table, Td, Th } from '../components/ui/Table'
import { useDebouncedValue } from '../hooks/useDebouncedValue'
import { api } from '../lib/api'
import { formatDate, formatMoney, formatNumber, initials } from '../lib/format'
import { queryKeys } from '../lib/queryKeys'

const PAGE_SIZE = 20

export function StudentsPage() {
  const navigate = useNavigate()
  const [searchText, setSearchText] = useState('')
  const [page, setPage] = useState(1)
  const search = useDebouncedValue(searchText.trim(), 300)

  const params = { search, page, pageSize: PAGE_SIZE }
  const query = useQuery({
    queryKey: queryKeys.studentList(params),
    queryFn: ({ signal }) => api.students.list(params, signal),
    // Keep the current rows on screen while the next page or search result is loading.
    placeholderData: keepPreviousData,
  })

  const students = query.data?.items ?? []
  const total = query.data?.totalCount ?? 0
  const pageCount = Math.max(1, Math.ceil(total / PAGE_SIZE))
  const firstRow = total === 0 ? 0 : (page - 1) * PAGE_SIZE + 1
  const lastRow = Math.min(page * PAGE_SIZE, total)

  const onSearchChange = (value: string) => {
    setSearchText(value)
    setPage(1)
  }

  return (
    <>
      <PageHeader
        title="Students"
        description="Every admitted student with what they owe. Open a student to receive a payment."
        actions={
          <Link to="/admission">
            <Button icon={<UserPlus className="size-4" aria-hidden />}>New admission</Button>
          </Link>
        }
      />

      <Card>
        <div className="flex flex-wrap items-center justify-between gap-3 border-b border-slate-100 px-5 py-4">
          <div className="relative w-full max-w-md">
            <Search className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-slate-400" aria-hidden />
            <input
              type="search"
              value={searchText}
              onChange={(event) => onSearchChange(event.target.value)}
              placeholder="Search by name or mobile number"
              aria-label="Search students by name or mobile number"
              className="h-10 w-full rounded-lg border border-slate-300 bg-white pr-9 pl-9 text-sm shadow-xs transition placeholder:text-slate-400 hover:border-slate-400 focus:border-brand-500 focus:ring-4 focus:ring-brand-500/15 focus:outline-none [&::-webkit-search-cancel-button]:hidden"
            />
            {searchText !== '' && (
              <button
                type="button"
                onClick={() => onSearchChange('')}
                aria-label="Clear search"
                className="absolute top-1/2 right-2 flex size-6 -translate-y-1/2 items-center justify-center rounded text-slate-400 hover:bg-slate-100 hover:text-slate-700"
              >
                <X className="size-4" aria-hidden />
              </button>
            )}
          </div>
          <div className="flex items-center gap-2 text-sm text-slate-500" aria-live="polite">
            {query.isFetching && <Spinner className="size-4" />}
            {query.data && (
              <span>
                {total === 0 ? 'No students' : `${formatNumber(total)} student${total === 1 ? '' : 's'}`}
                {search && ' found'}
              </span>
            )}
          </div>
        </div>

        {query.isPending ? (
          <div className="space-y-3 p-5" role="status" aria-label="Loading students">
            {Array.from({ length: 6 }, (_, i) => (
              <Skeleton key={i} className="h-12 w-full" />
            ))}
          </div>
        ) : query.isError ? (
          <ErrorState error={query.error} what="the student list" onRetry={() => void query.refetch()} retrying={query.isFetching} />
        ) : students.length === 0 ? (
          search ? (
            <EmptyState icon={<Search className="size-6" aria-hidden />} title={`No student matches "${search}"`}>
              Check the spelling, or search with part of the mobile number instead.
            </EmptyState>
          ) : (
            <EmptyState
              icon={<Users className="size-6" aria-hidden />}
              title="No students yet"
              action={
                <Link to="/admission">
                  <Button icon={<UserPlus className="size-4" aria-hidden />}>Admit the first student</Button>
                </Link>
              }
            >
              Students appear here as soon as they are admitted.
            </EmptyState>
          )
        ) : (
          <>
            <Table>
              <thead>
                <tr>
                  <Th>Student</Th>
                  <Th>Program</Th>
                  <Th numeric>Payable</Th>
                  <Th numeric>Paid</Th>
                  <Th numeric>Due</Th>
                  <Th>
                    <span className="sr-only">Open</span>
                  </Th>
                </tr>
              </thead>
              <tbody>
                {students.map((student) => (
                  <tr
                    key={student.id}
                    onClick={() => navigate(`/students/${student.id}`)}
                    className="cursor-pointer transition-colors hover:bg-brand-50/40"
                  >
                    <Td>
                      <div className="flex items-center gap-3">
                        <span className="flex size-9 shrink-0 items-center justify-center rounded-full bg-brand-100 text-xs font-semibold text-brand-700">
                          {initials(student.name)}
                        </span>
                        <div className="min-w-0">
                          <Link
                            to={`/students/${student.id}`}
                            onClick={(event) => event.stopPropagation()}
                            className="block truncate font-semibold text-slate-900 hover:text-brand-700"
                          >
                            {student.name}
                          </Link>
                          <span className="tabular text-[13px] text-slate-500">
                            {student.mobile} · #{student.id}
                          </span>
                        </div>
                      </div>
                    </Td>
                    <Td>
                      <div className="max-w-xs truncate text-slate-800">{student.programName}</div>
                      <div className="text-[13px] text-slate-500">
                        {student.branchName} · admitted {formatDate(student.enrolledAt)}
                      </div>
                    </Td>
                    <Td numeric className="text-slate-700">
                      {formatMoney(student.totalPayable)}
                    </Td>
                    <Td numeric className="text-slate-700">
                      {formatMoney(student.totalPaid)}
                    </Td>
                    <Td numeric>
                      {student.due === 0 ? (
                        <Badge tone="success">Fully paid</Badge>
                      ) : (
                        <span className="font-semibold text-rose-600">{formatMoney(student.due)}</span>
                      )}
                    </Td>
                    <Td className="w-10 text-slate-400">
                      <ChevronRight className="size-4" aria-hidden />
                    </Td>
                  </tr>
                ))}
              </tbody>
            </Table>

            <div className="flex flex-wrap items-center justify-between gap-3 px-5 py-3 text-sm text-slate-600">
              <span>
                Showing <span className="font-semibold text-slate-900">{firstRow}</span>-
                <span className="font-semibold text-slate-900">{lastRow}</span> of{' '}
                <span className="font-semibold text-slate-900">{formatNumber(total)}</span>
              </span>
              <div className="flex items-center gap-2">
                <Button
                  size="sm"
                  variant="secondary"
                  disabled={page <= 1 || query.isFetching}
                  onClick={() => setPage((p) => Math.max(1, p - 1))}
                  icon={<ChevronLeft className="size-4" aria-hidden />}
                >
                  Previous
                </Button>
                <span className="tabular px-1">
                  Page {page} of {pageCount}
                </span>
                <Button
                  size="sm"
                  variant="secondary"
                  disabled={page >= pageCount || query.isFetching}
                  onClick={() => setPage((p) => p + 1)}
                >
                  Next
                  <ChevronRight className="size-4" aria-hidden />
                </Button>
              </div>
            </div>
          </>
        )}
      </Card>
    </>
  )
}
