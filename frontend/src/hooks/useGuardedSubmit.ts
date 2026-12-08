import { useCallback, useRef, useState } from 'react'
import { ApiError } from '../lib/api'
import { newIdempotencyKey } from '../lib/idempotency'

/**
 * Wraps an action that must happen at most once per click - "Receive payment", "Reverse", "Save admission".
 *
 * Three layers stop a double click from creating two payments:
 *
 *  1. `busy` is a ref, so it flips synchronously. The second click of a fast double click is
 *     ignored even though React has not re-rendered (and disabled the button) yet.
 *  2. `pending` drives the disabled/spinner state of the button.
 *  3. Every call carries an Idempotency-Key. The same key is re-used until the action has
 *     definitely succeeded, so even a retry after "server did not answer" cannot be applied
 *     twice - the server recognises the key and returns the first result.
 */
export function useGuardedSubmit<TInput, TResult>(action: (input: TInput, idempotencyKey: string) => Promise<TResult>) {
  const busy = useRef(false)
  const key = useRef(newIdempotencyKey())
  const [pending, setPending] = useState(false)

  const submit = useCallback(
    async (input: TInput): Promise<TResult | undefined> => {
      if (busy.current) return undefined
      busy.current = true
      setPending(true)

      try {
        const result = await action(input, key.current)
        // Done. Whatever is submitted next is a new piece of work and gets a new key.
        key.current = newIdempotencyKey()
        return result
      } catch (error) {
        // The server says this key already belongs to another saved transaction: stop re-using it.
        if (error instanceof ApiError && error.code === 'idempotency_key_reused') {
          key.current = newIdempotencyKey()
        }
        throw error
      } finally {
        busy.current = false
        setPending(false)
      }
    },
    [action],
  )

  return { submit, pending }
}
