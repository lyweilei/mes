import { describe, expect, it } from 'vitest'

import { barPercents, formatBytes, lastDaysRange } from './usage-display'

describe('usage-display', () => {
  it('formatBytes 按 1024 进制换算', () => {
    expect(formatBytes(0)).toBe('0 B')
    expect(formatBytes(512)).toBe('512 B')
    expect(formatBytes(1536)).toBe('1.50 KB')
    expect(formatBytes(5 * 1024 ** 3)).toBe('5.00 GB')
  })

  it('lastDaysRange 含两端共 30 天，可跨月', () => {
    expect(lastDaysRange(new Date(2026, 11, 18))).toEqual(['2026-11-19', '2026-12-18'])
    expect(lastDaysRange(new Date(2026, 0, 5), 7)).toEqual(['2025-12-30', '2026-01-05'])
  })

  it('barPercents 相对最大值，全零不除零', () => {
    expect(barPercents([0, 5, 10])).toEqual([0, 50, 100])
    expect(barPercents([0, 0])).toEqual([0, 0])
    expect(barPercents([])).toEqual([])
  })
})
