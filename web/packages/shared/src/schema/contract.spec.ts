import { describe, expect, it } from 'vitest'

import { compareDecimal } from './checker'
import {
  SCHEMA_CONTRACT_VERSION,
  isSortableType,
  isSupportedSchemaVersion,
  operatorsFor,
} from './contract'

describe('isSupportedSchemaVersion', () => {
  it.each(['1.0', '1.7', '1.12', SCHEMA_CONTRACT_VERSION])('%s 受支持', (v) => {
    expect(isSupportedSchemaVersion(v)).toBe(true)
  })

  it.each([null, undefined, '', '2.0', '0.9', '1', '1.0.0', '1.x', 'v1.0'])('%s 不受支持', (v) => {
    expect(isSupportedSchemaVersion(v)).toBe(false)
  })
})

describe('operatorsFor', () => {
  it('计算字段按结果类型取运算符', () => {
    expect(operatorsFor({ type: 'formula', formula: { resultType: 'switch' } })).toEqual(['eq'])
  })

  it('缺少结果类型的计算字段没有运算符', () => {
    expect(operatorsFor({ type: 'formula' })).toEqual([])
  })
})

describe('isSortableType', () => {
  it.each(['multiSelect', 'textarea', 'attachment'] as const)('%s 不可排序', (t) => {
    expect(isSortableType(t)).toBe(false)
  })

  it('text 可排序', () => {
    expect(isSortableType('text')).toBe(true)
  })
})

describe('compareDecimal', () => {
  it.each([
    ['1', '2', -1],
    ['10', '9.999', 1],
    ['1.50', '1.5', 0],
    ['-0', '0.000', 0],
    ['-1', '0', -1],
    ['-2', '-10', 1],
    ['007.1', '7.10', 0],
    ['999999999999.999999', '999999999999.999998', 1],
    ['0.000001', '0', 1],
  ])('compare(%s, %s) = %i', (a, b, expected) => {
    expect(compareDecimal(a, b)).toBe(expected)
  })
})
