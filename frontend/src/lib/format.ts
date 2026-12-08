/**
 * Everything the user sees - dates, times, "today" - is Bangladesh time (Asia/Dhaka, UTC+6),
 * no matter what time zone the cashier's computer is set to. All of that knowledge lives here.
 */
export const BD_TIME_ZONE = 'Asia/Dhaka'
const BD_OFFSET = '+06:00'

const moneyFormat = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 0 })

/** 125000 -> "৳1,25,000" (Bangladeshi digit grouping). */
export function formatMoney(amount: number): string {
  const sign = amount < 0 ? '-' : ''
  return `${sign}৳${moneyFormat.format(Math.abs(amount))}`
}

export function formatNumber(value: number): string {
  return moneyFormat.format(value)
}

/** 15 -> "15%", 12.5 -> "12.5%" */
export function formatPercent(value: number): string {
  return `${Number(value.toFixed(2))}%`
}

const dateTimeFormat = new Intl.DateTimeFormat('en-GB', {
  timeZone: BD_TIME_ZONE,
  day: '2-digit',
  month: 'short',
  year: 'numeric',
  hour: 'numeric',
  minute: '2-digit',
  hour12: true,
})

const dateFormat = new Intl.DateTimeFormat('en-GB', {
  timeZone: BD_TIME_ZONE,
  day: '2-digit',
  month: 'short',
  year: 'numeric',
})

const timeFormat = new Intl.DateTimeFormat('en-GB', {
  timeZone: BD_TIME_ZONE,
  hour: 'numeric',
  minute: '2-digit',
  hour12: true,
})

const longDateFormat = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'UTC',
  weekday: 'long',
  day: 'numeric',
  month: 'long',
  year: 'numeric',
})

const upperMeridiem = (text: string) => text.replace(/\b(am|pm)\b/, (m) => m.toUpperCase())

/** An instant shown as Bangladesh date and time: "08 Dec 2026, 2:30 PM". */
export function formatDateTime(instant: string | Date): string {
  return upperMeridiem(dateTimeFormat.format(new Date(instant)))
}

/** An instant shown as its Bangladesh date: "08 Dec 2026". */
export function formatDate(instant: string | Date): string {
  return dateFormat.format(new Date(instant))
}

/** An instant shown as its Bangladesh time: "2:30 PM". */
export function formatTime(instant: string | Date): string {
  return upperMeridiem(timeFormat.format(new Date(instant)))
}

/** A calendar date "2026-12-08" written out: "Tuesday, 8 December 2026". No time zone involved. */
export function formatCalendarDate(date: string): string {
  const [year, month, day] = date.split('-').map(Number)
  return longDateFormat.format(new Date(Date.UTC(year, month - 1, day, 12)))
}

function dhakaParts(instant: Date): Record<string, string> {
  const parts = new Intl.DateTimeFormat('en-GB', {
    timeZone: BD_TIME_ZONE,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).formatToParts(instant)

  return Object.fromEntries(parts.map((part) => [part.type, part.value]))
}

/** Today's date in Bangladesh as "YYYY-MM-DD" - the value of a date input. */
export function todayInDhaka(now: Date = new Date()): string {
  const p = dhakaParts(now)
  return `${p.year}-${p.month}-${p.day}`
}

/** The current Bangladesh wall-clock time as "YYYY-MM-DDTHH:mm" - the value of a datetime-local input. */
export function nowInDhakaInput(now: Date = new Date()): string {
  const p = dhakaParts(now)
  return `${p.year}-${p.month}-${p.day}T${p.hour}:${p.minute}`
}

/**
 * A datetime-local value has no time zone. The cashier typed Bangladesh time, so we say so
 * explicitly before sending it: "2026-12-08T14:30" -> "2026-12-08T14:30:00+06:00".
 */
export function dhakaInputToIso(value: string): string {
  const withSeconds = value.length === 16 ? `${value}:00` : value
  return `${withSeconds}${BD_OFFSET}`
}

/** Initials for the avatar circle: "Rahim Uddin" -> "RU". */
export function initials(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean)
  if (words.length === 0) return '?'
  if (words.length === 1) return words[0].slice(0, 2).toUpperCase()
  return (words[0][0] + words[words.length - 1][0]).toUpperCase()
}
