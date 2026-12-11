import { describe, expect, it } from 'vitest'

import { emptySegment, moveSegment, toSaveRequest, validateSegments } from './numbering-draft'

const serial = emptySegment('serial')

describe('numbering-draft', () => {
  it('合法规则通过校验', () => {
    expect(
      validateSegments(
        [
          { kind: 'prefix', text: 'M-' },
          emptySegment('date'),
          emptySegment('category', ['c']),
          serial,
        ],
        ['c'],
      ),
    ).toEqual([])
  })

  it('分段为空 / 过多 / 流水段不是恰好一个', () => {
    expect(validateSegments([], [])[0]?.field).toBe('segments')
    expect(validateSegments(Array(9).fill(serial), [])[0]?.messageKey).toBe('validation.max')
    expect(validateSegments([{ kind: 'prefix', text: 'A' }], []).map((e) => e.field)).toEqual([
      'segments',
    ])
    expect(validateSegments([serial, serial], []).map((e) => e.field)).toEqual(['segments'])
  })

  it('各分段的字段级错误带下标路径', () => {
    const errors = validateSegments(
      [
        { kind: 'prefix', text: '' },
        { kind: 'prefix', text: 'a b' },
        { kind: 'date', dateFormat: null },
        { kind: 'category', categoryKey: 'x' },
        { kind: 'serial', length: 13, start: 1 },
      ],
      ['c'],
    )
    expect(errors.map((e) => `${e.field}:${e.messageKey}`)).toEqual([
      'segments[0].text:validation.required',
      'segments[1].text:validation.pattern',
      'segments[2].dateFormat:validation.required',
      'segments[3].categoryKey:validation.pattern',
      'segments[4].length:validation.max',
    ])
  })

  it('流水起始值不能超过位数能表示的最大值', () => {
    const errors = validateSegments([{ kind: 'serial', length: 2, start: 100 }], [])
    expect(errors[0]).toMatchObject({ field: 'segments[0].start', args: { max: 99 } })
  })

  it('保存请求只带各类型用到的属性', () => {
    const request = toSaveRequest(
      'auto',
      [
        { kind: 'prefix', text: 'A', length: 5, reset: 'daily' },
        { kind: 'serial', length: 3 },
      ],
      7,
    )
    expect(request).toEqual({
      mode: 'auto',
      version: 7,
      segments: [
        { kind: 'prefix', text: 'A' },
        { kind: 'serial', length: 3, start: null, reset: 'never' },
      ],
    })
  })

  it('移动分段', () => {
    const list = [{ kind: 'prefix' }, { kind: 'date' }, { kind: 'serial' }]
    expect(moveSegment(list, 1, -1).map((s) => s.kind)).toEqual(['date', 'prefix', 'serial'])
    expect(moveSegment(list, 0, -1).map((s) => s.kind)).toEqual(['prefix', 'date', 'serial'])
    expect(moveSegment(list, 2, 1)).toHaveLength(3)
  })
})
