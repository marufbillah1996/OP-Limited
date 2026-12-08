import { useQuery, useQueryClient } from '@tanstack/react-query'
import { BookOpen, Building2, Check, GraduationCap, Pencil, Plus, Trash2, X } from 'lucide-react'
import { useCallback, useState } from 'react'
import type { FormEvent } from 'react'
import { Button } from '../components/ui/Button'
import { Card, CardHeader, PageHeader } from '../components/ui/Card'
import { Alert, EmptyState, ErrorState, LoadingBlock } from '../components/ui/Feedback'
import { Field, Input } from '../components/ui/Form'
import { Table, Td, Th } from '../components/ui/Table'
import { useBranch } from '../context/BranchContext'
import { useToast } from '../context/ToastContext'
import { useGuardedSubmit } from '../hooks/useGuardedSubmit'
import { ApiError, api, errorMessage } from '../lib/api'
import { formatDate, formatMoney } from '../lib/format'
import { queryKeys } from '../lib/queryKeys'
import type { Course, Program } from '../lib/types'

const MAX_FEE = 10_000_000
const digitsOnly = (value: string) => value.replace(/\D/g, '').replace(/^0+(?=\d)/, '').slice(0, 8)

function feeProblem(text: string): string | undefined {
  if (text === '') return 'Fee is required.'
  const fee = Number(text)
  if (!Number.isSafeInteger(fee) || fee <= 0) return 'Fee must be a whole number greater than zero.'
  if (fee > MAX_FEE) return `Fee cannot be more than ${formatMoney(MAX_FEE)}.`
  return undefined
}

export function SetupPage() {
  return (
    <>
      <PageHeader title="Setup" description="For administrators: branches, programs, courses and course fees." />
      <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,5fr)_minmax(0,7fr)]">
        <BranchesSection />
        <ProgramsSection />
      </div>
    </>
  )
}

// ----------------------------------------------------------------------------------------------
// Branches
// ----------------------------------------------------------------------------------------------

function BranchesSection() {
  const { branches, branch: selected, selectBranch, isLoading, error, refetch } = useBranch()
  const queryClient = useQueryClient()
  const toast = useToast()
  const [name, setName] = useState('')
  const [nameError, setNameError] = useState<string | undefined>()
  const [formError, setFormError] = useState<string | null>(null)

  const create = useCallback((branchName: string) => api.branches.create(branchName), [])
  const { submit, pending } = useGuardedSubmit(create)

  const onSubmit = async (event: FormEvent) => {
    event.preventDefault()
    setFormError(null)

    const clean = name.trim().replace(/\s+/g, ' ')
    if (clean === '') return setNameError('Branch name is required.')
    if (clean.length < 2) return setNameError('Branch name must be at least 2 characters.')
    setNameError(undefined)

    try {
      const created = await submit(clean)
      if (!created) return

      setName('')
      toast.success('Branch created', `${created.name} · receipt code ${created.code}`)
      await queryClient.invalidateQueries({ queryKey: queryKeys.branches })
      // The very first branch becomes "your branch" so work can start straight away.
      if (!selected) selectBranch(created.id)
    } catch (caught) {
      if (caught instanceof ApiError && (caught.field('name') || caught.status === 409)) {
        setNameError(caught.field('name') ?? caught.message)
      } else {
        setFormError(errorMessage(caught))
      }
    }
  }

  return (
    <Card>
      <CardHeader
        title="Branches"
        description="Each branch gets a 3-digit code. It is the first part of every receipt number issued there."
        icon={<Building2 className="size-4.5" aria-hidden />}
      />

      <form onSubmit={onSubmit} noValidate className="flex items-start gap-3 border-b border-slate-100 p-5">
        <Field label="New branch name" error={nameError} className="flex-1">
          {(control) => (
            <Input
              {...control}
              value={name}
              onChange={(event) => {
                setName(event.target.value)
                if (nameError) setNameError(undefined)
              }}
              placeholder="e.g. Dhanmondi"
              maxLength={100}
              autoComplete="off"
              disabled={pending}
            />
          )}
        </Field>
        <Button type="submit" loading={pending} className="mt-[26px]" icon={<Plus className="size-4" aria-hidden />}>
          Add branch
        </Button>
      </form>

      {formError && (
        <div className="px-5 pt-4">
          <Alert tone="danger" title="The branch was not created">
            {formError}
          </Alert>
        </div>
      )}

      {isLoading ? (
        <LoadingBlock label="Loading branches..." />
      ) : error ? (
        <ErrorState error={error} what="the branches" onRetry={refetch} />
      ) : branches.length === 0 ? (
        <EmptyState icon={<Building2 className="size-6" aria-hidden />} title="No branches yet">
          Add the first branch above. Payments are always recorded against a branch.
        </EmptyState>
      ) : (
        <Table>
          <thead>
            <tr>
              <Th>Code</Th>
              <Th>Branch</Th>
              <Th>Created</Th>
            </tr>
          </thead>
          <tbody>
            {branches.map((branch) => (
              <tr key={branch.id}>
                <Td>
                  <span className="rounded-md bg-slate-100 px-2 py-1 font-mono text-[13px] font-semibold tracking-wider text-slate-700">
                    {branch.code}
                  </span>
                </Td>
                <Td className="font-medium text-slate-900">
                  {branch.name}
                  {selected?.id === branch.id && (
                    <span className="ml-2 rounded-full bg-brand-50 px-2 py-0.5 text-xs font-semibold whitespace-nowrap text-brand-700">Your branch</span>
                  )}
                </Td>
                <Td className="whitespace-nowrap text-slate-500">{formatDate(branch.createdAt)}</Td>
              </tr>
            ))}
          </tbody>
        </Table>
      )}
    </Card>
  )
}

// ----------------------------------------------------------------------------------------------
// Programs and courses
// ----------------------------------------------------------------------------------------------

interface CourseRow {
  key: number
  name: string
  fee: string
}

interface ProgramErrors {
  name?: string
  courses?: string
  rows: Record<number, { name?: string; fee?: string }>
}

const NO_ERRORS: ProgramErrors = { rows: {} }

function ProgramsSection() {
  const queryClient = useQueryClient()
  const toast = useToast()
  const query = useQuery({ queryKey: queryKeys.programs, queryFn: ({ signal }) => api.programs.list(signal) })

  const [name, setName] = useState('')
  const [rows, setRows] = useState<CourseRow[]>([{ key: 1, name: '', fee: '' }])
  const [nextKey, setNextKey] = useState(2)
  const [errors, setErrors] = useState<ProgramErrors>(NO_ERRORS)
  const [formError, setFormError] = useState<string | null>(null)

  const create = useCallback((input: { name: string; courses: { name: string; fee: number }[] }) => api.programs.create(input), [])
  const { submit, pending } = useGuardedSubmit(create)

  const updateRow = (key: number, patch: Partial<CourseRow>) =>
    setRows((current) => current.map((row) => (row.key === key ? { ...row, ...patch } : row)))

  const addRow = () => {
    setRows((current) => [...current, { key: nextKey, name: '', fee: '' }])
    setNextKey((key) => key + 1)
  }

  const onSubmit = async (event: FormEvent) => {
    event.preventDefault()
    setFormError(null)

    const found: ProgramErrors = { rows: {} }
    const cleanName = name.trim().replace(/\s+/g, ' ')
    if (cleanName === '') found.name = 'Program name is required.'
    else if (cleanName.length < 2) found.name = 'Program name must be at least 2 characters.'

    const seen = new Set<string>()
    for (const row of rows) {
      const rowErrors: { name?: string; fee?: string } = {}
      const courseName = row.name.trim().replace(/\s+/g, ' ')
      if (courseName === '') rowErrors.name = 'Course name is required.'
      else if (seen.has(courseName.toLowerCase())) rowErrors.name = 'This course is listed more than once.'
      seen.add(courseName.toLowerCase())

      rowErrors.fee = feeProblem(row.fee)
      if (rowErrors.name || rowErrors.fee) found.rows[row.key] = rowErrors
    }

    setErrors(found)
    if (found.name || Object.keys(found.rows).length > 0) return

    try {
      const created = await submit({
        name: cleanName,
        courses: rows.map((row) => ({ name: row.name.trim().replace(/\s+/g, ' '), fee: Number(row.fee) })),
      })
      if (!created) return

      setName('')
      setRows([{ key: nextKey, name: '', fee: '' }])
      setNextKey((key) => key + 1)
      setErrors(NO_ERRORS)
      toast.success('Program created', `${created.name} · ${created.courses.length} course${created.courses.length === 1 ? '' : 's'}`)
      void queryClient.invalidateQueries({ queryKey: queryKeys.programs })
    } catch (caught) {
      if (caught instanceof ApiError && (caught.field('name') || caught.code === 'program_name_taken')) {
        setErrors({ rows: {}, name: caught.field('name') ?? caught.message })
      } else if (caught instanceof ApiError && Object.keys(caught.fieldErrors).length > 0) {
        // The server names course fields "courses[0].fee"; map them back onto our rows.
        const rowErrors: ProgramErrors['rows'] = {}
        rows.forEach((row, index) => {
          const nameMessage = caught.field(`courses[${index}].name`)
          const feeMessage = caught.field(`courses[${index}].fee`)
          if (nameMessage || feeMessage) rowErrors[row.key] = { name: nameMessage, fee: feeMessage }
        })
        setErrors({ rows: rowErrors, courses: caught.field('courses') })
        setFormError(caught.message)
      } else {
        setFormError(errorMessage(caught))
      }
    }
  }

  return (
    <div className="space-y-6">
      <Card>
        <CardHeader
          title="New program"
          description={'A program is one batch, for example "Web Development - Spring 2027 Batch", with its courses and their fees.'}
          icon={<GraduationCap className="size-4.5" aria-hidden />}
        />
        <form onSubmit={onSubmit} noValidate className="space-y-5 p-5">
          <Field label="Program name" error={errors.name}>
            {(control) => (
              <Input
                {...control}
                value={name}
                onChange={(event) => setName(event.target.value)}
                placeholder="e.g. Web Development - Spring 2027 Batch"
                maxLength={150}
                autoComplete="off"
                disabled={pending}
              />
            )}
          </Field>

          <fieldset>
            <legend className="mb-2 text-sm font-medium text-slate-700">Courses</legend>
            <div className="space-y-3">
              {rows.map((row, index) => {
                const rowErrors = errors.rows[row.key]
                return (
                  <div key={row.key} className="grid grid-cols-[minmax(0,1fr)_140px_auto] items-start gap-2">
                    <div>
                      <Input
                        aria-label={`Course ${index + 1} name`}
                        value={row.name}
                        invalid={Boolean(rowErrors?.name)}
                        onChange={(event) => updateRow(row.key, { name: event.target.value })}
                        placeholder={index === 0 ? 'e.g. Frontend' : 'Course name'}
                        maxLength={100}
                        autoComplete="off"
                        disabled={pending}
                      />
                      {rowErrors?.name && (
                        <p role="alert" className="mt-1 text-[13px] text-rose-600">
                          {rowErrors.name}
                        </p>
                      )}
                    </div>
                    <div>
                      <Input
                        aria-label={`Course ${index + 1} fee`}
                        value={row.fee}
                        invalid={Boolean(rowErrors?.fee)}
                        onChange={(event) => updateRow(row.key, { fee: digitsOnly(event.target.value) })}
                        placeholder="Fee"
                        inputMode="numeric"
                        prefix="৳"
                        autoComplete="off"
                        disabled={pending}
                        className="tabular"
                      />
                      {rowErrors?.fee && (
                        <p role="alert" className="mt-1 text-[13px] text-rose-600">
                          {rowErrors.fee}
                        </p>
                      )}
                    </div>
                    <button
                      type="button"
                      onClick={() => setRows((current) => current.filter((r) => r.key !== row.key))}
                      disabled={rows.length === 1 || pending}
                      aria-label={`Remove course ${index + 1}`}
                      className="flex size-10 items-center justify-center rounded-lg text-slate-400 transition hover:bg-rose-50 hover:text-rose-600 disabled:cursor-not-allowed disabled:opacity-30 disabled:hover:bg-transparent disabled:hover:text-slate-400"
                    >
                      <Trash2 className="size-4" aria-hidden />
                    </button>
                  </div>
                )
              })}
            </div>
            {errors.courses && (
              <p role="alert" className="mt-2 text-[13px] text-rose-600">
                {errors.courses}
              </p>
            )}
            <button
              type="button"
              onClick={addRow}
              disabled={pending || rows.length >= 50}
              className="mt-3 inline-flex items-center gap-1.5 text-sm font-semibold text-brand-600 hover:text-brand-800 disabled:opacity-50"
            >
              <Plus className="size-4" aria-hidden />
              Add another course
            </button>
          </fieldset>

          {formError && (
            <Alert tone="danger" title="The program was not created">
              {formError}
            </Alert>
          )}

          <div className="flex justify-end">
            <Button type="submit" loading={pending}>
              {pending ? 'Creating...' : 'Create program'}
            </Button>
          </div>
        </form>
      </Card>

      <Card>
        <CardHeader
          title="Programs and course fees"
          description="Changing a fee affects new admissions only. Students already admitted keep the fee they were admitted with."
          icon={<BookOpen className="size-4.5" aria-hidden />}
        />
        {query.isPending ? (
          <LoadingBlock label="Loading programs..." />
        ) : query.isError ? (
          <ErrorState error={query.error} what="the programs" onRetry={() => void query.refetch()} retrying={query.isFetching} />
        ) : query.data.length === 0 ? (
          <EmptyState icon={<GraduationCap className="size-6" aria-hidden />} title="No programs yet">
            Create the first program with the form above.
          </EmptyState>
        ) : (
          <ul className="divide-y divide-slate-100">
            {query.data.map((program) => (
              <ProgramItem key={program.id} program={program} />
            ))}
          </ul>
        )}
      </Card>
    </div>
  )
}

function ProgramItem({ program }: { program: Program }) {
  const total = program.courses.reduce((sum, course) => sum + course.fee, 0)
  return (
    <li className="px-5 py-4">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h3 className="font-semibold text-slate-900">{program.name}</h3>
        <p className="tabular text-[13px] text-slate-500">
          {program.courses.length} course{program.courses.length === 1 ? '' : 's'} · all courses {formatMoney(total)}
        </p>
      </div>
      <ul className="mt-3 divide-y divide-slate-100 rounded-lg border border-slate-200">
        {program.courses.map((course) => (
          <CourseFeeRow key={course.id} course={course} />
        ))}
      </ul>
    </li>
  )
}

/** One course with its fee and an inline "change fee" editor. */
function CourseFeeRow({ course }: { course: Course }) {
  const queryClient = useQueryClient()
  const toast = useToast()
  const [editing, setEditing] = useState(false)
  const [feeText, setFeeText] = useState('')
  const [error, setError] = useState<string | undefined>()

  const update = useCallback((fee: number) => api.programs.updateCourseFee(course.id, fee), [course.id])
  const { submit, pending } = useGuardedSubmit(update)

  const startEditing = () => {
    setFeeText(String(course.fee))
    setError(undefined)
    setEditing(true)
  }

  const onSubmit = async (event: FormEvent) => {
    event.preventDefault()
    const problem = feeProblem(feeText)
    if (problem) return setError(problem)

    const fee = Number(feeText)
    if (fee === course.fee) return setEditing(false)

    try {
      const updated = await submit(fee)
      if (!updated) return

      setEditing(false)
      toast.success('Fee updated', `${course.name}: ${formatMoney(course.fee)} → ${formatMoney(updated.fee)}. Students already admitted are not affected.`)
      void queryClient.invalidateQueries({ queryKey: queryKeys.programs })
    } catch (caught) {
      setError(caught instanceof ApiError ? (caught.field('fee') ?? caught.message) : errorMessage(caught))
    }
  }

  if (!editing) {
    return (
      <li className="flex items-center justify-between gap-3 px-4 py-2.5">
        <span className="min-w-0 truncate text-sm font-medium text-slate-800">{course.name}</span>
        <span className="flex shrink-0 items-center gap-2">
          <span className="tabular text-sm font-semibold text-slate-900">{formatMoney(course.fee)}</span>
          <Button size="sm" variant="ghost" onClick={startEditing} icon={<Pencil className="size-3.5" aria-hidden />} aria-label={`Change the fee of ${course.name}`}>
            Change fee
          </Button>
        </span>
      </li>
    )
  }

  return (
    <li className="bg-brand-50/40 px-4 py-3">
      <form onSubmit={onSubmit} noValidate className="flex flex-wrap items-center justify-between gap-3">
        <span className="min-w-0 truncate text-sm font-medium text-slate-800">{course.name}</span>
        <span className="flex items-center gap-2">
          <Input
            aria-label={`New fee for ${course.name}`}
            value={feeText}
            invalid={Boolean(error)}
            onChange={(event) => {
              setFeeText(digitsOnly(event.target.value))
              setError(undefined)
            }}
            onKeyDown={(event) => event.key === 'Escape' && !pending && setEditing(false)}
            inputMode="numeric"
            prefix="৳"
            autoFocus
            disabled={pending}
            className="tabular h-9 w-36"
          />
          <Button type="submit" size="sm" loading={pending} icon={<Check className="size-3.5" aria-hidden />}>
            Save
          </Button>
          <Button size="sm" variant="ghost" onClick={() => setEditing(false)} disabled={pending} aria-label="Cancel">
            <X className="size-4" aria-hidden />
          </Button>
        </span>
      </form>
      {error && (
        <p role="alert" className="mt-2 text-right text-[13px] text-rose-600">
          {error}
        </p>
      )}
    </li>
  )
}
