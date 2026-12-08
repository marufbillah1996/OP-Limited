/**
 * The same fee arithmetic as the backend (Domain/DiscountCalculator.cs), used only to PREVIEW an
 * admission while the form is being filled in. The figures that count are the ones the server
 * returns after saving.
 *
 * Whole taka, integer maths: a percentage with up to two decimals is held as basis points
 * (12.5% = 1250), so nothing here can pick up a floating-point error.
 */
export interface FeeLine {
  courseId: number
  courseName: string
  fee: number
  discount: number
  payable: number
}

export interface FeeBreakdown {
  lines: FeeLine[]
  totalFee: number
  totalDiscount: number
  totalPayable: number
}

/** "12.5" -> 1250. Returns null when the text is not a percentage from 0 to 100 with at most 2 decimals. */
export function parsePercentToBasisPoints(text: string): number | null {
  const trimmed = text.trim()
  if (trimmed === '') return 0
  if (!/^\d{1,3}(\.\d{1,2})?$/.test(trimmed)) return null

  const [whole, fraction = ''] = trimmed.split('.')
  const basisPoints = Number(whole) * 100 + Number(fraction.padEnd(2, '0'))
  return basisPoints <= 10_000 ? basisPoints : null
}

/** total fee x percent / 100, rounded to whole taka; exactly .5 goes up (87.5 -> 88). */
export function totalDiscount(totalFee: number, basisPoints: number): number {
  return Math.floor((totalFee * basisPoints + 5_000) / 10_000)
}

export function calculateFees(
  courses: { id: number; name: string; fee: number }[],
  basisPoints: number,
): FeeBreakdown {
  const totalFee = courses.reduce((sum, course) => sum + course.fee, 0)
  const discount = totalDiscount(totalFee, basisPoints)

  // Largest-remainder method: floor every course's share, then hand the left-over taka to the
  // courses that lost the biggest fraction, so the lines always add up to the total.
  const shares = courses.map((course, index) => {
    const scaled = course.fee * basisPoints
    return { index, floor: Math.floor(scaled / 10_000), remainder: scaled % 10_000 }
  })

  let leftover = discount - shares.reduce((sum, share) => sum + share.floor, 0)
  const discounts = shares.map((share) => share.floor)
  for (const share of [...shares].sort((a, b) => b.remainder - a.remainder || a.index - b.index)) {
    if (leftover <= 0) break
    discounts[share.index] += 1
    leftover -= 1
  }

  return {
    lines: courses.map((course, index) => ({
      courseId: course.id,
      courseName: course.name,
      fee: course.fee,
      discount: discounts[index],
      payable: course.fee - discounts[index],
    })),
    totalFee,
    totalDiscount: discount,
    totalPayable: totalFee - discount,
  }
}
