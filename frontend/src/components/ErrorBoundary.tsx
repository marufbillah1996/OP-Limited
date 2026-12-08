import { RefreshCw, TriangleAlert } from 'lucide-react'
import { Component } from 'react'
import type { ErrorInfo, ReactNode } from 'react'

interface Props {
  children: ReactNode
}

interface State {
  failed: boolean
}

/**
 * Last safety net. If a screen throws while rendering, the user sees an explanation and a way
 * to recover instead of a blank white page.
 */
export class ErrorBoundary extends Component<Props, State> {
  state: State = { failed: false }

  static getDerivedStateFromError(): State {
    return { failed: true }
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error('Screen crashed', error, info.componentStack)
  }

  render() {
    if (!this.state.failed) return this.props.children

    return (
      <div className="flex min-h-screen items-center justify-center bg-slate-50 p-6">
        <div role="alert" className="w-full max-w-md rounded-2xl border border-slate-200 bg-white p-8 text-center shadow-pop">
          <span className="mx-auto flex size-12 items-center justify-center rounded-full bg-amber-50 text-amber-600">
            <TriangleAlert className="size-6" aria-hidden />
          </span>
          <h1 className="mt-4 text-lg font-semibold text-slate-900">This screen ran into a problem</h1>
          <p className="mt-2 text-sm leading-relaxed text-slate-600">
            Nothing you saved has been lost. Reload the page to continue. If you were in the middle of receiving a payment,
            check the student&apos;s payment list before entering it again.
          </p>
          <button
            type="button"
            onClick={() => window.location.reload()}
            className="mt-6 inline-flex h-10 items-center gap-2 rounded-lg bg-brand-600 px-4 text-sm font-semibold text-white hover:bg-brand-700"
          >
            <RefreshCw className="size-4" aria-hidden />
            Reload the page
          </button>
        </div>
      </div>
    )
  }
}
