import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { Compass } from 'lucide-react'
import { BrowserRouter, Link, Navigate, Route, Routes } from 'react-router-dom'
import { ErrorBoundary } from './components/ErrorBoundary'
import { AppLayout } from './components/layout/AppLayout'
import { Button } from './components/ui/Button'
import { Card } from './components/ui/Card'
import { EmptyState } from './components/ui/Feedback'
import { BranchProvider } from './context/BranchContext'
import { ToastProvider } from './context/ToastContext'
import { ApiError } from './lib/api'
import { AdmissionPage } from './pages/AdmissionPage'
import { CollectionsPage } from './pages/CollectionsPage'
import { DueReportPage } from './pages/DueReportPage'
import { SetupPage } from './pages/SetupPage'
import { StudentDetailPage } from './pages/StudentDetailPage'
import { StudentsPage } from './pages/StudentsPage'

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      // Money screens should be fresh: re-read when the cashier comes back to the tab.
      staleTime: 5_000,
      refetchOnWindowFocus: true,
      // Retry once when the server did not answer; never retry a definite answer such as 404 or 422.
      retry: (failureCount, error) => failureCount < 1 && (!(error instanceof ApiError) || error.isUnreachable || error.status >= 500),
      retryDelay: 800,
    },
  },
})

function NotFoundPage() {
  return (
    <Card>
      <EmptyState
        icon={<Compass className="size-6" aria-hidden />}
        title="This page does not exist"
        action={
          <Link to="/students">
            <Button>Go to students</Button>
          </Link>
        }
      >
        The address may be mistyped, or the page may have moved.
      </EmptyState>
    </Card>
  )
}

export default function App() {
  return (
    <ErrorBoundary>
      <QueryClientProvider client={queryClient}>
        <ToastProvider>
          <BrowserRouter>
            <BranchProvider>
              <Routes>
                <Route element={<AppLayout />}>
                  <Route index element={<Navigate to="/students" replace />} />
                  <Route path="students" element={<StudentsPage />} />
                  <Route path="students/:studentId" element={<StudentDetailPage />} />
                  <Route path="admission" element={<AdmissionPage />} />
                  <Route path="collections" element={<CollectionsPage />} />
                  <Route path="due-report" element={<DueReportPage />} />
                  <Route path="setup" element={<SetupPage />} />
                  <Route path="*" element={<NotFoundPage />} />
                </Route>
              </Routes>
            </BranchProvider>
          </BrowserRouter>
        </ToastProvider>
      </QueryClientProvider>
    </ErrorBoundary>
  )
}
