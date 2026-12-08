import { describe, expect, it } from 'vitest'
import { calculateFees, parsePercentToBasisPoints, totalDiscount } from './discount'

describe('parsePercentToBasisPoints', () => {
  it('accepts 0-100 with at most two decimals', () => {
    expect(parsePercentToBasisPoints('')).toBe(0)
    expect(parsePercentToBasisPoints('0')).toBe(0)
    expect(parsePercentToBasisPoints('15')).toBe(1500)
    expect(parsePercentToBasisPoints('12.5')).toBe(1250)
    expect(parsePercentToBasisPoints('33.33')).toBe(3333)
    expect(parsePercentToBasisPoints('100')).toBe(10000)
  })

  it('rejects everything else', () => {
    for (const bad of ['-1', '100.01', '150', '12.345', 'abc', '1e2', '.5', '5.']) {
      expect(parsePercentToBasisPoints(bad)).toBeNull()
    }
  })
})

describe('totalDiscount', () => {
  it('rounds to whole taka with exactly .5 going up', () => {
    expect(totalDiscount(875, 1000)).toBe(88) // 87.5 -> 88, the example in the brief
    expect(totalDiscount(874, 1000)).toBe(87) // 87.4
    expect(totalDiscount(1, 5000)).toBe(1) // 0.5
    expect(totalDiscount(1, 4999)).toBe(0)
    expect(totalDiscount(999, 3333)).toBe(333) // 332.9667
    expect(totalDiscount(30000, 1500)).toBe(4500)
  })
})

describe('calculateFees', () => {
  // The same vectors as the backend's DiscountCalculatorTests - the preview must agree with the server.
  it('shares the rounded total between the courses', () => {
    const result = calculateFees(
      [
        { id: 1, name: 'A', fee: 500 },
        { id: 2, name: 'B', fee: 250 },
        { id: 3, name: 'C', fee: 125 },
      ],
      1000,
    )

    expect(result.totalFee).toBe(875)
    expect(result.totalDiscount).toBe(88)
    expect(result.totalPayable).toBe(787)
    expect(result.lines.map((l) => l.discount)).toEqual([50, 25, 13])
    expect(result.lines.map((l) => l.payable)).toEqual([450, 225, 112])
  })

  it('breaks ties by course order', () => {
    const result = calculateFees(
      [
        { id: 1, name: 'A', fee: 10 },
        { id: 2, name: 'B', fee: 10 },
        { id: 3, name: 'C', fee: 10 },
      ],
      1500,
    )

    expect(result.totalDiscount).toBe(5)
    expect(result.lines.map((l) => l.discount)).toEqual([2, 2, 1])
  })

  it('always adds up, for any input', () => {
    let seed = 20261208
    const random = (max: number) => {
      seed = (seed * 1103515245 + 12345) % 2147483648
      return seed % max
    }

    for (let run = 0; run < 2000; run++) {
      const courses = Array.from({ length: 1 + random(8) }, (_, i) => ({ id: i, name: `C${i}`, fee: 1 + random(200000) }))
      const result = calculateFees(courses, random(10001))

      expect(result.lines.reduce((sum, l) => sum + l.discount, 0)).toBe(result.totalDiscount)
      expect(result.lines.reduce((sum, l) => sum + l.payable, 0)).toBe(result.totalPayable)
      for (const line of result.lines) {
        expect(line.discount).toBeGreaterThanOrEqual(0)
        expect(line.discount).toBeLessThanOrEqual(line.fee)
      }
    }
  })
})
