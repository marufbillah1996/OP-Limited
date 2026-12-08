import { useQuery } from '@tanstack/react-query'
import { createContext, useCallback, useContext, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import { api } from '../lib/api'
import { queryKeys } from '../lib/queryKeys'
import type { Branch } from '../lib/types'

const STORAGE_KEY = 'feeledger.branchId'

interface BranchState {
  branches: Branch[]
  /** The branch this counter is working as. Payments are recorded in its name. */
  branch: Branch | null
  selectBranch: (branchId: number | null) => void
  isLoading: boolean
  error: unknown
  refetch: () => void
}

const BranchContext = createContext<BranchState | null>(null)

function readStoredBranchId(): number | null {
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY)
    const id = raw === null ? NaN : Number(raw)
    return Number.isInteger(id) && id > 0 ? id : null
  } catch {
    // Private browsing can block storage; the app then simply asks for the branch each visit.
    return null
  }
}

/**
 * There is no login. The cashier picks a branch once from the dropdown at the top of the page;
 * the choice is remembered on this computer, which is how a real counter PC would be used.
 */
export function BranchProvider({ children }: { children: ReactNode }) {
  const [branchId, setBranchId] = useState<number | null>(readStoredBranchId)

  const query = useQuery({
    queryKey: queryKeys.branches,
    queryFn: ({ signal }) => api.branches.list(signal),
    staleTime: 60_000,
  })

  const selectBranch = useCallback((id: number | null) => {
    setBranchId(id)
    try {
      if (id === null) window.localStorage.removeItem(STORAGE_KEY)
      else window.localStorage.setItem(STORAGE_KEY, String(id))
    } catch {
      // Ignore: the selection still works for this visit.
    }
  }, [])

  const value = useMemo<BranchState>(() => {
    const branches = query.data ?? []
    return {
      branches,
      // A remembered id that no longer exists (e.g. a fresh database) is simply treated as "not chosen".
      branch: branches.find((b) => b.id === branchId) ?? null,
      selectBranch,
      isLoading: query.isPending,
      error: query.error,
      refetch: () => void query.refetch(),
    }
  }, [query, branchId, selectBranch])

  return <BranchContext.Provider value={value}>{children}</BranchContext.Provider>
}

export function useBranch(): BranchState {
  const state = useContext(BranchContext)
  if (!state) throw new Error('useBranch must be used inside <BranchProvider>')
  return state
}
