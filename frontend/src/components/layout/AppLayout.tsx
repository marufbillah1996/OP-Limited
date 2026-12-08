import { Banknote, Building2, ChartPie, Clock, ReceiptText, Settings, UserPlus, Users } from 'lucide-react'
import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Link, NavLink, Outlet } from 'react-router-dom'
import { useBranch } from '../../context/BranchContext'
import { ApiError } from '../../lib/api'
import { cn } from '../../lib/cn'
import { formatDateTime } from '../../lib/format'
import { Alert } from '../ui/Feedback'
import { Button } from '../ui/Button'

interface NavItem {
  to: string
  label: string
  icon: ReactNode
}

const NAV: { heading: string; items: NavItem[] }[] = [
  {
    heading: 'Front desk',
    items: [
      { to: '/students', label: 'Students', icon: <Users className="size-4.5" aria-hidden /> },
      { to: '/admission', label: 'New admission', icon: <UserPlus className="size-4.5" aria-hidden /> },
    ],
  },
  {
    heading: 'Reports',
    items: [
      { to: '/collections', label: 'Daily collection', icon: <Banknote className="size-4.5" aria-hidden /> },
      { to: '/due-report', label: 'Due report', icon: <ChartPie className="size-4.5" aria-hidden /> },
    ],
  },
  {
    heading: 'Admin',
    items: [{ to: '/setup', label: 'Setup', icon: <Settings className="size-4.5" aria-hidden /> }],
  },
]

function Brand() {
  return (
    <Link to="/students" className="flex items-center gap-3 rounded-lg">
      <span className="flex size-9 items-center justify-center rounded-xl bg-brand-500 text-white shadow-lg shadow-brand-900/40">
        <ReceiptText className="size-5" aria-hidden />
      </span>
      <span className="leading-tight">
        <span className="block text-[15px] font-semibold tracking-tight text-white">FeeLedger</span>
        <span className="block text-[11px] font-medium text-slate-400">Student fee &amp; due</span>
      </span>
    </Link>
  )
}

/** The clock always shows Bangladesh time, even on a computer set to another time zone. */
function BangladeshClock({ className }: { className?: string }) {
  const [now, setNow] = useState(() => new Date())

  useEffect(() => {
    const timer = window.setInterval(() => setNow(new Date()), 15_000)
    return () => window.clearInterval(timer)
  }, [])

  return (
    <div className={cn('flex items-center gap-2 text-[13px]', className)} title="All dates and times in this app are Bangladesh time (GMT+6)">
      <Clock className="size-4 shrink-0 opacity-70" aria-hidden />
      <span className="tabular">{formatDateTime(now)}</span>
      <span className="rounded bg-current/10 px-1.5 py-0.5 text-[10px] font-semibold tracking-wide">Bangladesh · GMT+6</span>
    </div>
  )
}

function BranchSelector() {
  const { branches, branch, selectBranch, isLoading, error } = useBranch()
  const missing = !isLoading && !error && branch === null

  return (
    <label
      className={cn(
        'flex h-10 items-center gap-2 rounded-lg border bg-white pr-1 pl-3 shadow-xs transition',
        missing ? 'border-amber-400 ring-4 ring-amber-400/20' : 'border-slate-300 hover:border-slate-400',
      )}
    >
      <Building2 className={cn('size-4 shrink-0', missing ? 'text-amber-600' : 'text-brand-600')} aria-hidden />
      <span className="hidden text-[13px] font-medium text-slate-500 sm:inline">Your branch</span>
      <select
        aria-label="Your branch"
        value={branch?.id ?? ''}
        disabled={isLoading || Boolean(error) || branches.length === 0}
        onChange={(event) => selectBranch(event.target.value === '' ? null : Number(event.target.value))}
        className="h-8 max-w-44 min-w-32 rounded-md border-0 bg-transparent pr-7 pl-1 text-sm font-semibold text-slate-900 focus:outline-none disabled:text-slate-400 sm:max-w-56"
      >
        <option value="">
          {isLoading ? 'Loading...' : error ? 'Unavailable' : branches.length === 0 ? 'No branches yet' : 'Select branch...'}
        </option>
        {branches.map((b) => (
          <option key={b.id} value={b.id}>
            {b.name} ({b.code})
          </option>
        ))}
      </select>
    </label>
  )
}

function navLinkClass({ isActive }: { isActive: boolean }) {
  return cn(
    'flex items-center gap-3 rounded-lg px-3 py-2 text-sm font-medium transition-colors',
    isActive ? 'bg-white/10 text-white shadow-inner' : 'text-slate-300 hover:bg-white/5 hover:text-white',
  )
}

/** Tells the user, on every screen, when something basic is wrong: server down, or no branch chosen. */
function GlobalNotices() {
  const { branches, branch, isLoading, error, refetch } = useBranch()

  if (error) {
    const unreachable = error instanceof ApiError && error.isUnreachable
    return (
      <Alert
        tone="danger"
        className="mb-6"
        title={unreachable ? 'Cannot reach the server' : 'The server reported a problem'}
        action={
          <Button size="sm" variant="secondary" onClick={refetch}>
            Try again
          </Button>
        }
      >
        {error instanceof ApiError ? error.message : 'Please try again.'}
      </Alert>
    )
  }

  if (isLoading) return null

  if (branches.length === 0) {
    return (
      <Alert
        tone="info"
        className="mb-6"
        title="Welcome! Start by creating a branch"
        action={
          <Link to="/setup">
            <Button size="sm">Open setup</Button>
          </Link>
        }
      >
        Nothing has been set up yet. Create a branch and a program in Setup, then you can admit students and receive payments.
      </Alert>
    )
  }

  if (branch === null) {
    return (
      <Alert tone="warning" className="mb-6" title="Select your branch">
        Choose your branch from the dropdown at the top right. Admissions and payments are recorded in that branch&apos;s name.
      </Alert>
    )
  }

  return null
}

export function AppLayout() {
  return (
    <div className="min-h-screen lg:pl-64">
      {/* Sidebar - desktop */}
      <aside className="no-print fixed inset-y-0 left-0 z-30 hidden w-64 flex-col bg-linear-to-b from-ink-900 to-ink-950 lg:flex">
        <div className="px-5 pt-6 pb-5">
          <Brand />
        </div>
        <nav className="flex-1 space-y-6 overflow-y-auto px-3 py-2" aria-label="Main">
          {NAV.map((group) => (
            <div key={group.heading}>
              <p className="px-3 pb-2 text-[11px] font-semibold tracking-wider text-slate-500 uppercase">{group.heading}</p>
              <ul className="space-y-1">
                {group.items.map((item) => (
                  <li key={item.to}>
                    <NavLink to={item.to} className={navLinkClass}>
                      {item.icon}
                      {item.label}
                    </NavLink>
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </nav>
        <p className="border-t border-white/10 px-5 py-4 text-xs leading-relaxed text-slate-500">
          All dates and times are shown in Bangladesh time (GMT+6).
        </p>
      </aside>

      {/* Top bar */}
      <header className="no-print sticky top-0 z-20 border-b border-slate-200 bg-white/85 backdrop-blur">
        <div className="flex h-16 items-center justify-between gap-3 px-4 sm:px-6 lg:px-8">
          <div className="flex items-center gap-3 lg:hidden">
            <span className="flex size-9 items-center justify-center rounded-xl bg-brand-600 text-white">
              <ReceiptText className="size-5" aria-hidden />
            </span>
            <span className="hidden text-[15px] font-semibold tracking-tight text-slate-900 sm:block">FeeLedger</span>
          </div>
          <BangladeshClock className="hidden text-slate-600 lg:flex" />
          <BranchSelector />
        </div>

        {/* Navigation - phones and tablets */}
        <nav className="flex gap-1 overflow-x-auto border-t border-slate-100 px-3 py-2 lg:hidden" aria-label="Main">
          {NAV.flatMap((group) => group.items).map((item) => (
            <NavLink
              key={item.to}
              to={item.to}
              className={({ isActive }) =>
                cn(
                  'flex shrink-0 items-center gap-2 rounded-lg px-3 py-1.5 text-sm font-medium whitespace-nowrap',
                  isActive ? 'bg-brand-50 text-brand-700' : 'text-slate-600 hover:bg-slate-100',
                )
              }
            >
              {item.icon}
              {item.label}
            </NavLink>
          ))}
        </nav>
      </header>

      <main className="mx-auto w-full max-w-7xl px-4 py-6 sm:px-6 lg:px-8 lg:py-8">
        <GlobalNotices />
        <Outlet />
      </main>
    </div>
  )
}
