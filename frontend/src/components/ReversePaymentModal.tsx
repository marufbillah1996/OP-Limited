import { Undo2 } from 'lucide-react'
import { useCallback, useState } from 'react'
import type { FormEvent } from 'react'
import { useBranch } from '../context/BranchContext'
import { useGuardedSubmit } from '../hooks/useGuardedSubmit'
import { ApiError, SAFE_RETRY_HINT, api, errorMessage, isOutcomeUnknown } from '../lib/api'
import { formatDateTime, formatMoney } from '../lib/format'
import type { Payment, ReversalResult } from '../lib/types'
import { Button } from './ui/Button'
import { Alert } from './ui/Feedback'
import { Field, Textarea } from './ui/Form'
import { Modal } from './ui/Modal'

interface ReversePaymentModalProps {
  payment: Payment
  studentName: string
  onClose: () => void
  onReversed: (result: ReversalResult) => void
  /** Called when the attempt failed in a way that means the screen may be out of date. */
  onStale: () => void
}

const MIN_REASON = 3
const MAX_REASON = 500

/**
 * Rendered only while a payment is being reversed (the parent mounts it with a `key`), so every
 * opening starts with an empty reason and its own idempotency key.
 */
export function ReversePaymentModal({ payment, studentName, onClose, onReversed, onStale }: ReversePaymentModalProps) {
  const { branch } = useBranch()
  const [reason, setReason] = useState('')
  const [reasonError, setReasonError] = useState<string | undefined>()
  const [formError, setFormError] = useState<string | null>(null)
  const [unconfirmed, setUnconfirmed] = useState(false)

  const reverse = useCallback(
    (input: { reason: string; branchId?: number }, key: string) => api.payments.reverse(payment.id, input, key),
    [payment.id],
  )
  const { submit, pending } = useGuardedSubmit(reverse)

  const onSubmit = async (event: FormEvent) => {
    event.preventDefault()
    setFormError(null)

    const clean = reason.trim().replace(/\s+/g, ' ')
    if (clean.length === 0) return setReasonError('Please write the reason for reversing this payment.')
    if (clean.length < MIN_REASON) return setReasonError(`The reason must be at least ${MIN_REASON} characters.`)
    setReasonError(undefined)

    try {
      const result = await submit({ reason: clean, branchId: branch?.id })
      if (result) onReversed(result)
    } catch (error) {
      if (error instanceof ApiError && error.field('reason')) setReasonError(error.field('reason'))
      setFormError(errorMessage(error))
      setUnconfirmed(isOutcomeUnknown(error))
      // Already reversed by someone else, or we do not know what happened: reload what is behind the dialog.
      if (!(error instanceof ApiError) || error.status !== 400) onStale()
    }
  }

  return (
    <Modal
      open
      onClose={onClose}
      busy={pending}
      title="Reverse this payment?"
      description="The payment stays on record and is marked as reversed. The amount goes back to the student's due. This cannot be undone."
    >
      <form onSubmit={onSubmit} noValidate>
        <dl className="tabular grid grid-cols-2 gap-x-4 gap-y-3 rounded-lg border border-slate-200 bg-slate-50 p-4 text-sm">
          <div>
            <dt className="text-xs font-medium text-slate-500">Receipt no.</dt>
            <dd className="font-mono font-semibold tracking-wider text-slate-900">{payment.receiptNo}</dd>
          </div>
          <div className="text-right">
            <dt className="text-xs font-medium text-slate-500">Amount</dt>
            <dd className="text-base font-semibold text-slate-900">{formatMoney(payment.amount)}</dd>
          </div>
          <div>
            <dt className="text-xs font-medium text-slate-500">Student</dt>
            <dd className="font-medium text-slate-800">{studentName}</dd>
          </div>
          <div className="text-right">
            <dt className="text-xs font-medium text-slate-500">Received</dt>
            <dd className="text-slate-800">
              {formatDateTime(payment.receivedAt)}
              <span className="block text-xs text-slate-500">{payment.branchName}</span>
            </dd>
          </div>
        </dl>

        <Field
          label="Reason for reversal"
          error={reasonError}
          hint="For example: wrong amount typed, entered for the wrong student."
          className="mt-4"
        >
          {(control) => (
            <Textarea
              {...control}
              data-autofocus
              value={reason}
              onChange={(event) => {
                setReason(event.target.value)
                if (reasonError) setReasonError(undefined)
              }}
              maxLength={MAX_REASON}
              rows={3}
              disabled={pending}
              placeholder="Why is this payment being reversed?"
            />
          )}
        </Field>

        {formError && (
          <Alert tone="danger" className="mt-4" title={unconfirmed ? 'The reversal could not be confirmed' : 'The payment was not reversed'}>
            {formError}
            {unconfirmed && <span className="mt-1 block">{SAFE_RETRY_HINT}</span>}
          </Alert>
        )}

        <div className="mt-5 flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button variant="secondary" onClick={onClose} disabled={pending}>
            Keep the payment
          </Button>
          <Button type="submit" variant="danger" loading={pending} icon={<Undo2 className="size-4" aria-hidden />}>
            {pending ? 'Reversing...' : 'Reverse payment'}
          </Button>
        </div>
      </form>
    </Modal>
  )
}
