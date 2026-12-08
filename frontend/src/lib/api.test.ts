import { describe, expect, it } from 'vitest'
import { ApiError, errorMessage, toApiError } from './api'
import { resolveApiBaseUrl } from './config'

describe('toApiError', () => {
  it('uses the message the backend wrote for the user', () => {
    const error = toApiError(422, {
      title: 'Not allowed',
      status: 422,
      detail: 'Amount 5,000 is more than the current due of 3,000 taka. You can receive at most 3,000.',
      code: 'amount_exceeds_due',
    })

    expect(error).toBeInstanceOf(ApiError)
    expect(error.status).toBe(422)
    expect(error.code).toBe('amount_exceeds_due')
    expect(error.message).toContain('more than the current due')
    expect(error.isUnreachable).toBe(false)
  })

  it('keeps per-field messages of a validation error', () => {
    const error = toApiError(400, {
      detail: 'Some fields are invalid. Please correct them and try again.',
      code: 'validation_failed',
      errors: { mobile: ['Enter a valid 11-digit mobile number, for example 01712345678.'] },
    })

    expect(error.field('mobile')).toContain('11-digit')
    expect(error.field('name')).toBeUndefined()
  })

  it('still says something sensible when the body is not a problem document', () => {
    expect(toApiError(500, undefined).message).toMatch(/went wrong on the server/i)
    expect(toApiError(503, '<html>Bad gateway</html>').message).toMatch(/temporarily unavailable/i)
    expect(toApiError(404, {}).message).toMatch(/could not be found/i)
    expect(toApiError(418, null).code).toBe('http_418')
  })
})

describe('errorMessage', () => {
  it('never shows a raw exception to the user', () => {
    expect(errorMessage(new ApiError(0, 'network', 'Cannot reach the server.'))).toBe('Cannot reach the server.')
    expect(errorMessage(new TypeError("Cannot read properties of undefined (reading 'x')"))).toBe(
      'Something unexpected happened. Please try again.',
    )
  })
})

describe('resolveApiBaseUrl', () => {
  it('prefers runtime config, then build-time config, then the default from the brief', () => {
    expect(resolveApiBaseUrl('https://api.example.com/', 'http://build:9000')).toBe('https://api.example.com')
    expect(resolveApiBaseUrl('', 'http://build:9000')).toBe('http://build:9000')
    expect(resolveApiBaseUrl(undefined, '  ')).toBe('http://localhost:8080')
    expect(resolveApiBaseUrl(undefined, undefined)).toBe('http://localhost:8080')
  })
})
