import { describe, expect, it } from 'vitest'
import {
  dhakaInputToIso,
  formatCalendarDate,
  formatDate,
  formatDateTime,
  formatMoney,
  formatPercent,
  formatTime,
  initials,
  nowInDhakaInput,
  todayInDhaka,
} from './format'

describe('Bangladesh time formatting', () => {
  // These must hold whatever TZ the test machine (or the cashier's computer) is set to.
  it('shows an instant as Dhaka date and time', () => {
    expect(formatDateTime('2026-12-08T08:30:00Z')).toBe('08 Dec 2026, 2:30 PM')
    expect(formatDateTime('2026-12-08T14:30:00+06:00')).toBe('08 Dec 2026, 2:30 PM')
    expect(formatTime('2026-12-08T03:05:00Z')).toBe('9:05 AM')
  })

  it('rolls the date over at Dhaka midnight, not UTC midnight', () => {
    expect(formatDate('2026-12-07T17:59:59Z')).toBe('07 Dec 2026')
    expect(formatDate('2026-12-07T18:00:00Z')).toBe('08 Dec 2026')
    expect(formatDate('2026-12-31T20:00:00Z')).toBe('01 Jan 2027')
  })

  it('knows what "today" and "now" are in Dhaka', () => {
    const justBeforeMidnight = new Date('2026-12-07T17:59:00Z')
    const justAfterMidnight = new Date('2026-12-07T18:01:00Z')

    expect(todayInDhaka(justBeforeMidnight)).toBe('2026-12-07')
    expect(todayInDhaka(justAfterMidnight)).toBe('2026-12-08')
    expect(nowInDhakaInput(justBeforeMidnight)).toBe('2026-12-07T23:59')
    expect(nowInDhakaInput(justAfterMidnight)).toBe('2026-12-08T00:01')
  })

  it('stamps a datetime-local value as Bangladesh time before it is sent', () => {
    expect(dhakaInputToIso('2026-12-08T14:30')).toBe('2026-12-08T14:30:00+06:00')
    expect(new Date(dhakaInputToIso('2026-12-08T00:15')).toISOString()).toBe('2026-12-07T18:15:00.000Z')
  })

  it('writes out a calendar date without shifting it', () => {
    // Whether there is a comma after the weekday depends on the ICU version; both are fine.
    expect(formatCalendarDate('2026-12-08')).toMatch(/^Tuesday,? 8 December 2026$/)
    expect(formatCalendarDate('2027-01-01')).toContain('1 January 2027')
  })
})

describe('money and numbers', () => {
  it('formats whole taka with Bangladeshi digit grouping', () => {
    expect(formatMoney(0)).toBe('৳0')
    expect(formatMoney(950)).toBe('৳950')
    expect(formatMoney(12500)).toBe('৳12,500')
    expect(formatMoney(125000)).toBe('৳1,25,000')
    expect(formatMoney(-3800)).toBe('-৳3,800')
  })

  it('formats percentages without trailing zeros', () => {
    expect(formatPercent(15)).toBe('15%')
    expect(formatPercent(12.5)).toBe('12.5%')
    expect(formatPercent(33.33)).toBe('33.33%')
  })

  it('builds initials for the avatar', () => {
    expect(initials('Rahim Uddin')).toBe('RU')
    expect(initials('Karim')).toBe('KA')
    expect(initials('  Abdul  Karim  Khan ')).toBe('AK')
    expect(initials('')).toBe('?')
  })
})
