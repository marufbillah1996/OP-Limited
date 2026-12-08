import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowRight, BookOpen, Building2, CircleCheck, GraduationCap, HandCoins, UserPlus } from 'lucide-react'
import { useCallback, useMemo, useState } from 'react'
import type { FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { Button } from '../components/ui/Button'
import { Card, CardHeader, PageHeader } from '../components/ui/Card'
import { Alert, EmptyState, ErrorState, LoadingBlock } from '../components/ui/Feedback'
import { Field, Input, Select } from '../components/ui/Form'
import { Table, Td, Th } from '../components/ui/Table'
import { useBranch } from '../context/BranchContext'
import { useGuardedSubmit } from '../hooks/useGuardedSubmit'
import { ApiError, SAFE_RETRY_HINT, api, errorMessage, isOutcomeUnknown } from '../lib/api'
import type { AdmissionInput } from '../lib/api'
import { cn } from '../lib/cn'
import { calculateFees, parsePercentToBasisPoints } from '../lib/discount'
import { formatMoney, formatPercent } from '../lib/format'
import { queryKeys } from '../lib/queryKeys'
import type { StudentDetail } from '../lib/types'

type Errors = Partial<Record<'name' | 'mobile' | 'programId' | 'courseIds' | 'discountPercent' | 'branchId', string>>

const MOBILE_PATTERN = /^01\d{9}$/

function normaliseMobile(raw: string): string {
  let digits = raw.replace(/[\s-]/g, '')
  if (digits.startsWith('+88')) digits = digits.slice(3)
  else if (digits.length === 13 && digits.startsWith('88')) digits = digits.slice(2)
  return digits
}

export function AdmissionPage() {
  const { branch } = useBranch()
  const queryClient = useQueryClient()

  const programsQuery = useQuery({ queryKey: queryKeys.programs, queryFn: ({ signal }) => api.programs.list(signal) })
  const programs = useMemo(() => programsQuery.data ?? [], [programsQuery.data])

  const [name, setName] = useState('')
  const [mobile, setMobile] = useState('')
  const [programId, setProgramId] = useState<number | null>(null)
  const [courseIds, setCourseIds] = useState<number[]>([])
  const [discountText, setDiscountText] = useState('')
  const [errors, setErrors] = useState<Errors>({})
  const [formError, setFormError] = useState<string | null>(null)
  const [unconfirmed, setUnconfirmed] = useState(false)
  const [admitted, setAdmitted] = useState<StudentDetail | null>(null)

  const program = programs.find((p) => p.id === programId) ?? null
  const basisPoints = parsePercentToBasisPoints(discountText)

  // Live preview while typing. The saved figures always come from the server.
  const preview = useMemo(() => {
    const selected = (program?.courses ?? []).filter((course) => courseIds.includes(course.id))
    return calculateFees(selected, basisPoints ?? 0)
  }, [program, courseIds, basisPoints])

  const admit = useCallback((input: AdmissionInput, key: string) => api.students.admit(input, key), [])
  const { submit, pending } = useGuardedSubmit(admit)

  const selectProgram = (id: number | null) => {
    setProgramId(id)
    // Picking a program selects all of its courses; the cashier un-ticks what the student does not want.
    setCourseIds(id === null ? [] : (programs.find((p) => p.id === id)?.courses.map((c) => c.id) ?? []))
    setErrors((current) => ({ ...current, programId: undefined, courseIds: undefined }))
  }

  const toggleCourse = (courseId: number) => {
    setCourseIds((current) => (current.includes(courseId) ? current.filter((id) => id !== courseId) : [...current, courseId]))
    setErrors((current) => ({ ...current, courseIds: undefined }))
  }

  const validate = (): Errors => {
    const found: Errors = {}
    const cleanName = name.trim().replace(/\s+/g, ' ')
    if (cleanName === '') found.name = 'Student name is required.'
    else if (cleanName.length < 2) found.name = 'Student name must be at least 2 characters.'
    else if (cleanName.length > 100) found.name = 'Student name must be at most 100 characters.'

    if (mobile.trim() === '') found.mobile = 'Mobile number is required.'
    else if (!MOBILE_PATTERN.test(normaliseMobile(mobile))) found.mobile = 'Enter a valid 11-digit mobile number, for example 01712345678.'

    if (programId === null) found.programId = 'Select a program.'
    else if (courseIds.length === 0) found.courseIds = 'Select at least one course.'

    if (basisPoints === null) found.discountPercent = 'Discount must be between 0 and 100 with at most 2 decimal places.'
    if (!branch) found.branchId = 'Select your branch at the top of the page first.'
    return found
  }

  const onSubmit = async (event: FormEvent) => {
    event.preventDefault()
    setFormError(null)

    const found = validate()
    setErrors(found)
    if (Object.keys(found).length > 0 || !branch || programId === null || basisPoints === null) return

    try {
      const student = await submit({
        name: name.trim().replace(/\s+/g, ' '),
        mobile: normaliseMobile(mobile),
        branchId: branch.id,
        programId,
        courseIds,
        discountPercent: basisPoints / 100,
      })
      if (!student) return // ignored second click

      setAdmitted(student) // the confirmation screen replaces the form
      void queryClient.invalidateQueries({ queryKey: queryKeys.students })
      void queryClient.invalidateQueries({ queryKey: queryKeys.allDueReports })
    } catch (error) {
      if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) {
        setErrors({
          name: error.field('name'),
          mobile: error.field('mobile'),
          programId: error.field('programId'),
          courseIds: error.field('courseIds'),
          discountPercent: error.field('discountPercent'),
          branchId: error.field('branchId'),
        })
      }
      setFormError(errorMessage(error))
      setUnconfirmed(isOutcomeUnknown(error))
      // Fees may have just changed, or the program list may be out of date: refresh it.
      void queryClient.invalidateQueries({ queryKey: queryKeys.programs })
    }
  }

  const startAnother = () => {
    setAdmitted(null)
    setName('')
    setMobile('')
    setProgramId(null)
    setCourseIds([])
    setDiscountText('')
    setErrors({})
    setFormError(null)
  }

  if (admitted) return <AdmissionSaved student={admitted} onAnother={startAnother} />

  return (
    <>
      <PageHeader title="New admission" description="Admit a student to a program. The fees are fixed for this student at the moment you save." />

      {programsQuery.isPending ? (
        <Card>
          <LoadingBlock label="Loading programs..." />
        </Card>
      ) : programsQuery.isError ? (
        <Card>
          <ErrorState
            error={programsQuery.error}
            what="the programs"
            onRetry={() => void programsQuery.refetch()}
            retrying={programsQuery.isFetching}
          />
        </Card>
      ) : programs.length === 0 ? (
        <Card>
          <EmptyState
            icon={<GraduationCap className="size-6" aria-hidden />}
            title="No programs yet"
            action={
              <Link to="/setup">
                <Button>Open setup</Button>
              </Link>
            }
          >
            A student is admitted to a program. Create a program with its courses in Setup first.
          </EmptyState>
        </Card>
      ) : (
        <form onSubmit={onSubmit} noValidate className="grid items-start gap-6 lg:grid-cols-[minmax(0,1fr)_380px]">
          <div className="space-y-6">
            <Card>
              <CardHeader title="Student" icon={<UserPlus className="size-4.5" aria-hidden />} />
              <div className="grid gap-5 p-5 sm:grid-cols-2">
                <Field label="Full name" error={errors.name}>
                  {(control) => (
                    <Input
                      {...control}
                      value={name}
                      onChange={(event) => setName(event.target.value)}
                      placeholder="e.g. Rahim Uddin"
                      autoComplete="off"
                      maxLength={100}
                      autoFocus
                    />
                  )}
                </Field>
                <Field label="Mobile number" error={errors.mobile} hint="11 digits, starting with 01">
                  {(control) => (
                    <Input
                      {...control}
                      value={mobile}
                      onChange={(event) => setMobile(event.target.value)}
                      placeholder="01712345678"
                      inputMode="tel"
                      autoComplete="off"
                      maxLength={17}
                    />
                  )}
                </Field>
              </div>
            </Card>

            <Card>
              <CardHeader title="Program and courses" icon={<BookOpen className="size-4.5" aria-hidden />} />
              <div className="space-y-5 p-5">
                <Field label="Program" error={errors.programId}>
                  {(control) => (
                    <Select
                      {...control}
                      value={programId ?? ''}
                      onChange={(event) => selectProgram(event.target.value === '' ? null : Number(event.target.value))}
                    >
                      <option value="">Select a program...</option>
                      {programs.map((p) => (
                        <option key={p.id} value={p.id}>
                          {p.name}
                        </option>
                      ))}
                    </Select>
                  )}
                </Field>

                {program && (
                  <fieldset>
                    <legend className="mb-1.5 flex w-full items-baseline justify-between text-sm font-medium text-slate-700">
                      <span>Courses</span>
                      <button
                        type="button"
                        className="text-[13px] font-semibold text-brand-600 hover:text-brand-800"
                        onClick={() =>
                          setCourseIds(courseIds.length === program.courses.length ? [] : program.courses.map((c) => c.id))
                        }
                      >
                        {courseIds.length === program.courses.length ? 'Clear all' : 'Select all'}
                      </button>
                    </legend>
                    <div className={cn('divide-y divide-slate-100 rounded-lg border', errors.courseIds ? 'border-rose-400' : 'border-slate-200')}>
                      {program.courses.map((course) => {
                        const checked = courseIds.includes(course.id)
                        return (
                          <label
                            key={course.id}
                            className={cn(
                              'flex cursor-pointer items-center gap-3 px-4 py-3 transition-colors first:rounded-t-lg last:rounded-b-lg',
                              checked ? 'bg-brand-50/60' : 'hover:bg-slate-50',
                            )}
                          >
                            <input
                              type="checkbox"
                              checked={checked}
                              onChange={() => toggleCourse(course.id)}
                              className="size-4 rounded border-slate-300 accent-brand-600"
                            />
                            <span className="flex-1 text-sm font-medium text-slate-800">{course.name}</span>
                            <span className="tabular text-sm font-semibold text-slate-700">{formatMoney(course.fee)}</span>
                          </label>
                        )
                      })}
                    </div>
                    {errors.courseIds && (
                      <p role="alert" className="mt-1.5 text-[13px] text-rose-600">
                        {errors.courseIds}
                      </p>
                    )}
                  </fieldset>
                )}

                <Field
                  label="Discount"
                  optional
                  error={errors.discountPercent}
                  hint="A percentage of the total fee, 0 to 100, up to 2 decimal places."
                  className="max-w-xs"
                >
                  {(control) => (
                    <Input
                      {...control}
                      value={discountText}
                      onChange={(event) => setDiscountText(event.target.value)}
                      placeholder="0"
                      inputMode="decimal"
                      suffix="%"
                      autoComplete="off"
                      maxLength={6}
                    />
                  )}
                </Field>
              </div>
            </Card>
          </div>

          {/* Summary */}
          <Card className="lg:sticky lg:top-24">
            <CardHeader title="Fee summary" description="Preview - the saved figures are shown after you save." />
            <div className="p-5">
              <div className={cn('mb-4 flex items-center gap-2.5 rounded-lg border px-3 py-2.5 text-sm', branch ? 'border-slate-200 bg-slate-50' : 'border-amber-300 bg-amber-50')}>
                <Building2 className={cn('size-4 shrink-0', branch ? 'text-brand-600' : 'text-amber-600')} aria-hidden />
                {branch ? (
                  <span className="text-slate-600">
                    Admitting at <span className="font-semibold text-slate-900">{branch.name}</span>
                  </span>
                ) : (
                  <span className="text-amber-900">Select your branch at the top of the page.</span>
                )}
              </div>

              {preview.lines.length === 0 ? (
                <p className="py-6 text-center text-sm text-slate-500">Select a program and its courses to see the fees.</p>
              ) : (
                <ul className="space-y-2.5 text-sm">
                  {preview.lines.map((line) => (
                    <li key={line.courseId} className="flex items-baseline justify-between gap-3">
                      <span className="min-w-0 truncate text-slate-600">{line.courseName}</span>
                      <span className="tabular shrink-0 text-right">
                        {line.discount > 0 && <span className="mr-2 text-xs text-slate-400 line-through">{formatMoney(line.fee)}</span>}
                        <span className="font-medium text-slate-800">{formatMoney(line.payable)}</span>
                      </span>
                    </li>
                  ))}
                </ul>
              )}

              <dl className="tabular mt-4 space-y-2 border-t border-slate-100 pt-4 text-sm">
                <div className="flex justify-between">
                  <dt className="text-slate-600">Total fee</dt>
                  <dd className="font-medium text-slate-800">{formatMoney(preview.totalFee)}</dd>
                </div>
                <div className="flex justify-between">
                  <dt className="text-slate-600">Discount{basisPoints ? ` (${formatPercent(basisPoints / 100)})` : ''}</dt>
                  <dd className="font-medium text-emerald-700">-{formatMoney(preview.totalDiscount)}</dd>
                </div>
                <div className="flex items-baseline justify-between border-t border-slate-100 pt-3">
                  <dt className="font-semibold text-slate-900">Payable</dt>
                  <dd className="text-2xl font-semibold tracking-tight text-slate-900">{formatMoney(preview.totalPayable)}</dd>
                </div>
              </dl>

              {formError && (
                <Alert tone="danger" className="mt-4" title={unconfirmed ? 'The admission could not be confirmed' : 'The admission was not saved'}>
                  {formError}
                  {unconfirmed && <span className="mt-1 block">{SAFE_RETRY_HINT}</span>}
                </Alert>
              )}
              {errors.branchId && !formError && (
                <Alert tone="warning" className="mt-4">
                  {errors.branchId}
                </Alert>
              )}

              <Button type="submit" size="lg" className="mt-5 w-full" loading={pending}>
                {pending ? 'Saving...' : 'Save admission'}
              </Button>
            </div>
          </Card>
        </form>
      )}
    </>
  )
}

/** After saving: the course-wise fee, discount and payable exactly as the server stored them. */
function AdmissionSaved({ student, onAnother }: { student: StudentDetail; onAnother: () => void }) {
  return (
    <>
      <PageHeader title="Admission saved" description="These figures are now fixed for this student, even if course fees change later." />
      <Card className="mx-auto max-w-3xl overflow-hidden">
        <div className="flex items-center gap-4 border-b border-emerald-100 bg-emerald-50/70 px-6 py-5">
          <span className="flex size-11 shrink-0 items-center justify-center rounded-full bg-emerald-600 text-white">
            <CircleCheck className="size-6" aria-hidden />
          </span>
          <div className="min-w-0">
            <p className="truncate text-lg font-semibold text-slate-900">{student.name}</p>
            <p className="tabular text-sm text-slate-600">
              Student #{student.id} · {student.mobile} · {student.branchName}
            </p>
          </div>
        </div>

        <div className="px-6 pt-5">
          <p className="text-sm text-slate-500">Program</p>
          <p className="font-semibold text-slate-900">{student.programName}</p>
        </div>

        <div className="mt-4">
          <Table>
            <thead>
              <tr>
                <Th className="pl-6">Course</Th>
                <Th numeric>Fee</Th>
                <Th numeric>Discount</Th>
                <Th numeric className="pr-6">
                  Payable
                </Th>
              </tr>
            </thead>
            <tbody>
              {student.courses.map((course) => (
                <tr key={course.courseId}>
                  <Td className="pl-6 font-medium text-slate-800">{course.courseName}</Td>
                  <Td numeric>{formatMoney(course.fee)}</Td>
                  <Td numeric className="text-emerald-700">
                    {course.discount > 0 ? `-${formatMoney(course.discount)}` : formatMoney(0)}
                  </Td>
                  <Td numeric className="pr-6 font-semibold text-slate-900">
                    {formatMoney(course.payable)}
                  </Td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr className="bg-slate-50/70">
                <Td className="border-b-0 pl-6 font-semibold text-slate-900">
                  Total{student.discountPercent > 0 && <span className="font-normal text-slate-500"> · {formatPercent(student.discountPercent)} discount</span>}
                </Td>
                <Td numeric className="border-b-0 font-semibold">
                  {formatMoney(student.totalFee)}
                </Td>
                <Td numeric className="border-b-0 font-semibold text-emerald-700">
                  {student.totalDiscount > 0 ? `-${formatMoney(student.totalDiscount)}` : formatMoney(0)}
                </Td>
                <Td numeric className="border-b-0 pr-6 text-lg font-semibold text-slate-900">
                  {formatMoney(student.totalPayable)}
                </Td>
              </tr>
            </tfoot>
          </Table>
        </div>

        <div className="flex flex-col-reverse gap-3 border-t border-slate-100 px-6 py-5 sm:flex-row sm:justify-end">
          <Button variant="secondary" onClick={onAnother} icon={<UserPlus className="size-4" aria-hidden />}>
            Admit another student
          </Button>
          <Link to={`/students/${student.id}`}>
            <Button className="w-full" icon={<HandCoins className="size-4" aria-hidden />}>
              Receive payment
              <ArrowRight className="size-4" aria-hidden />
            </Button>
          </Link>
        </div>
      </Card>
    </>
  )
}
