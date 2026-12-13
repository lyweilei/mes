import { describe, expect, it } from 'vitest'

import { roundQuantity } from './rounding'
import { readSample } from './test-samples'
import type { RoundingRule } from './types'

interface RoundingCase {
  value: string
  scale: number
  rule: RoundingRule
  expected: string
}

const { cases } = readSample<{ cases: RoundingCase[] }>('rounding-cases.json')

describe('roundQuantity', () => {
  it('共用舍入用例与服务端内核结果一致', () => {
    const mismatches = cases.filter((c) => roundQuantity(c.value, c.scale, c.rule) !== c.expected)
    expect(mismatches).toEqual([])
    expect(cases.length).toBeGreaterThan(100)
  })

  it.each([
    ['', 2, 'up'],
    ['1e3', 2, 'up'],
    ['.5', 2, 'up'],
    ['1.5', 7, 'up'],
    ['1.5', -1, 'up'],
    ['1.5', 1.5, 'up'],
    ['1.5', 0, 'ceil'],
  ])('不合法输入 %j / %d / %s 返回 null', (value, scale, rule) => {
    expect(roundQuantity(value, scale, rule as RoundingRule)).toBeNull()
  })

  it('整数位很长时不丢精度', () => {
    expect(roundQuantity('12345678901234567890.125', 2, 'half_up')).toBe('12345678901234567890.13')
  })
})
