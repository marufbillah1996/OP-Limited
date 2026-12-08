import { CircleAlert } from 'lucide-react'
import { useId } from 'react'
import type { InputHTMLAttributes, ReactNode, SelectHTMLAttributes, TextareaHTMLAttributes } from 'react'
import { cn } from '../../lib/cn'

const CONTROL =
  'block w-full rounded-lg border bg-white px-3 text-sm text-slate-900 shadow-xs transition placeholder:text-slate-400 ' +
  'focus:outline-none focus:ring-4 disabled:cursor-not-allowed disabled:bg-slate-50 disabled:text-slate-500'

const controlState = (invalid?: boolean) =>
  invalid
    ? 'border-rose-400 focus:border-rose-500 focus:ring-rose-500/15'
    : 'border-slate-300 hover:border-slate-400 focus:border-brand-500 focus:ring-brand-500/15'

interface FieldProps {
  label: string
  /** Shown in red under the control; also marks the control invalid for screen readers. */
  error?: string
  hint?: ReactNode
  optional?: boolean
  className?: string
  /** Receives the id and aria attributes to put on the control. */
  children: (control: { id: string; 'aria-invalid': boolean; 'aria-describedby': string | undefined }) => ReactNode
}

/** Label + control + hint/error, wired together for accessibility. */
export function Field({ label, error, hint, optional, className, children }: FieldProps) {
  const id = useId()
  const describedBy = error ? `${id}-error` : hint ? `${id}-hint` : undefined

  return (
    <div className={className}>
      <label htmlFor={id} className="mb-1.5 flex items-baseline justify-between text-sm font-medium text-slate-700">
        <span>{label}</span>
        {optional && <span className="text-xs font-normal text-slate-400">Optional</span>}
      </label>
      {children({ id, 'aria-invalid': Boolean(error), 'aria-describedby': describedBy })}
      {error ? (
        <p id={`${id}-error`} role="alert" className="mt-1.5 flex items-start gap-1.5 text-[13px] text-rose-600">
          <CircleAlert className="mt-0.5 size-3.5 shrink-0" aria-hidden />
          {error}
        </p>
      ) : (
        hint && (
          <p id={`${id}-hint`} className="mt-1.5 text-[13px] text-slate-500">
            {hint}
          </p>
        )
      )}
    </div>
  )
}

interface InputProps extends InputHTMLAttributes<HTMLInputElement> {
  invalid?: boolean
  /** Small adornment inside the left edge, e.g. the taka sign. */
  prefix?: string
  suffix?: string
}

export function Input({ invalid, prefix, suffix, className, ...rest }: InputProps) {
  const isInvalid = invalid ?? rest['aria-invalid'] === true
  const input = (
    <input
      className={cn(CONTROL, controlState(isInvalid), 'h-10', prefix && 'pl-8', suffix && 'pr-9', className)}
      {...rest}
    />
  )

  if (!prefix && !suffix) return input

  return (
    <div className="relative">
      {prefix && (
        <span className="pointer-events-none absolute inset-y-0 left-3 flex items-center text-sm font-medium text-slate-500">
          {prefix}
        </span>
      )}
      {input}
      {suffix && (
        <span className="pointer-events-none absolute inset-y-0 right-3 flex items-center text-sm text-slate-500">
          {suffix}
        </span>
      )}
    </div>
  )
}

interface SelectProps extends SelectHTMLAttributes<HTMLSelectElement> {
  invalid?: boolean
}

export function Select({ invalid, className, children, ...rest }: SelectProps) {
  const isInvalid = invalid ?? rest['aria-invalid'] === true
  return (
    <select className={cn(CONTROL, controlState(isInvalid), 'h-10 pr-8', className)} {...rest}>
      {children}
    </select>
  )
}

interface TextareaProps extends TextareaHTMLAttributes<HTMLTextAreaElement> {
  invalid?: boolean
}

export function Textarea({ invalid, className, ...rest }: TextareaProps) {
  const isInvalid = invalid ?? rest['aria-invalid'] === true
  return <textarea className={cn(CONTROL, controlState(isInvalid), 'min-h-24 py-2.5 leading-relaxed', className)} {...rest} />
}
