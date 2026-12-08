import { Printer, ReceiptText } from 'lucide-react'
import { formatDateTime, formatMoney } from '../lib/format'
import { Button } from './ui/Button'
import { Modal } from './ui/Modal'

export interface ReceiptData {
  receiptNo: string
  amount: number
  receivedAt: string
  branchName: string
  studentId: number
  studentName: string
  studentMobile: string
  programName: string
  /** Due right after this payment, when known (straight after receiving it). */
  dueAfter?: number
  /** Present when the payment has been reversed. */
  reversal?: { reason: string; reversedAt: string } | null
}

interface ReceiptModalProps {
  receipt: ReceiptData | null
  /** True right after a payment was taken: the heading confirms it. */
  justReceived?: boolean
  onClose: () => void
}

/** The receipt the cashier hands to the student. "Print" sends only the receipt to the printer. */
export function ReceiptModal({ receipt, justReceived = false, onClose }: ReceiptModalProps) {
  if (!receipt) return null

  return (
    <Modal
      open
      onClose={onClose}
      size="sm"
      title={justReceived ? 'Payment received' : 'Money receipt'}
      description={justReceived ? 'The payment is saved. Print the receipt for the student.' : undefined}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Close
          </Button>
          <Button onClick={() => window.print()} icon={<Printer className="size-4" aria-hidden />} data-autofocus>
            Print receipt
          </Button>
        </>
      }
    >
      <div className="print-area relative overflow-hidden rounded-xl border border-dashed border-slate-300 bg-white p-5">
        {receipt.reversal && (
          <div className="pointer-events-none absolute inset-0 flex items-center justify-center" aria-hidden>
            <span className="-rotate-12 rounded-lg border-4 border-rose-500/50 px-4 py-1 text-3xl font-black tracking-widest text-rose-500/50">
              REVERSED
            </span>
          </div>
        )}

        <div className="flex items-center justify-between gap-3 border-b border-slate-200 pb-4">
          <div className="flex items-center gap-2.5">
            <span className="flex size-9 items-center justify-center rounded-lg bg-brand-600 text-white">
              <ReceiptText className="size-5" aria-hidden />
            </span>
            <div className="leading-tight">
              <p className="text-sm font-semibold text-slate-900">Money Receipt</p>
              <p className="text-xs text-slate-500">{receipt.branchName} branch</p>
            </div>
          </div>
          <div className="text-right leading-tight">
            <p className="text-[11px] font-medium tracking-wide text-slate-500 uppercase">Receipt no.</p>
            <p className="font-mono text-base font-semibold tracking-wider text-slate-900">{receipt.receiptNo}</p>
          </div>
        </div>

        <dl className="mt-4 space-y-2.5 text-sm">
          <Row label="Received from" value={receipt.studentName} strong />
          <Row label="Student ID / mobile" value={`#${receipt.studentId} · ${receipt.studentMobile}`} />
          <Row label="Program" value={receipt.programName} />
          <Row label="Received on" value={`${formatDateTime(receipt.receivedAt)} (BD time)`} />
        </dl>

        <div className="mt-4 flex items-baseline justify-between rounded-lg bg-slate-50 px-4 py-3">
          <span className="text-sm font-medium text-slate-600">Amount received</span>
          <span className="tabular text-2xl font-semibold tracking-tight text-slate-900">{formatMoney(receipt.amount)}</span>
        </div>

        {receipt.dueAfter !== undefined && (
          <p className="tabular mt-3 text-right text-sm text-slate-600">
            Remaining due:{' '}
            <span className={receipt.dueAfter === 0 ? 'font-semibold text-emerald-700' : 'font-semibold text-slate-900'}>
              {receipt.dueAfter === 0 ? 'Nil - fully paid' : formatMoney(receipt.dueAfter)}
            </span>
          </p>
        )}

        {receipt.reversal && (
          <p className="mt-3 rounded-lg bg-rose-50 px-3 py-2 text-[13px] leading-relaxed text-rose-800">
            Reversed on {formatDateTime(receipt.reversal.reversedAt)}. Reason: {receipt.reversal.reason}
          </p>
        )}

        <p className="mt-5 border-t border-slate-200 pt-3 text-center text-[11px] text-slate-400">
          Computer-generated receipt · keep it for your records
        </p>
      </div>
    </Modal>
  )
}

function Row({ label, value, strong }: { label: string; value: string; strong?: boolean }) {
  return (
    <div className="flex items-baseline justify-between gap-4">
      <dt className="shrink-0 text-slate-500">{label}</dt>
      <dd className={strong ? 'text-right font-semibold text-slate-900' : 'text-right text-slate-800'}>{value}</dd>
    </div>
  )
}
