import type { FieldBase } from '@mes/shared'
import { describe, expect, it } from 'vitest'

import { EMPTY_TEXT, fieldHelp, fieldLabel, formatFieldValue, isKnownType } from './field-text'
import { inputToValue, valueToInput } from './input-value'

const t = (key: string) => `t:${key}`
const context = { t, locale: 'zh-CN' }
const base = (patch: Partial<FieldBase>): FieldBase => ({
  key: 'f',
  type: 'text',
  source: 'system',
  labelKey: 'field.x',
  ...patch,
})

describe('显示文本', () => {
  it('文本优先，其次资源键', () => {
    expect(fieldLabel(t, base({ label: 'A' }))).toBe('A')
    expect(fieldLabel(t, base({}))).toBe('t:field.x')
    expect(fieldHelp(t, base({}))).toBe('')
    expect(fieldHelp(t, base({ helpKey: 'help.x' }))).toBe('t:help.x')
  })

  it('空值显示占位', () => {
    expect(formatFieldValue(base({}), null, context)).toBe(EMPTY_TEXT)
    expect(formatFieldValue(base({}), undefined, context)).toBe(EMPTY_TEXT)
    expect(formatFieldValue(base({}), '', context)).toBe(EMPTY_TEXT)
  })

  it('选项显示名称，未知选项原样显示', () => {
    const field = base({
      type: 'select',
      options: [
        { value: 'a', label: 'A' },
        { value: 'b', labelKey: 'enum.b' },
      ],
    })
    expect(formatFieldValue(field, 'b', context)).toBe('t:enum.b')
    expect(formatFieldValue(field, 'z', context)).toBe('z')
    expect(formatFieldValue({ ...field, type: 'multiSelect' }, ['a', 'b'], context)).toEqual([
      'A',
      't:enum.b',
    ])
  })

  it('开关、日期时间、计算字段', () => {
    expect(formatFieldValue(base({ type: 'switch' }), false, context)).toBe('t:common.value.no')
    expect(formatFieldValue(base({ type: 'datetime' }), 'bad', context)).toBe('bad')
    expect(
      formatFieldValue(base({ type: 'datetime' }), '2026-12-09T08:30:00+08:00', context),
    ).not.toBe(EMPTY_TEXT)
    const formula = base({ type: 'formula', formula: { resultType: 'switch' } })
    expect(formatFieldValue(formula, true, context)).toBe('t:common.value.yes')
  })

  it('引用与附件取 display', () => {
    const display = { f: '结构件' }
    expect(formatFieldValue(base({ type: 'reference' }), 'id', { ...context, display })).toBe(
      '结构件',
    )
    expect(formatFieldValue(base({ type: 'reference' }), 'id', context)).toBe('id')
    expect(
      formatFieldValue(base({ type: 'attachment' }), ['id'], {
        ...context,
        display: { f: ['a.pdf'] },
      }),
    ).toEqual(['a.pdf'])
    expect(formatFieldValue(base({ type: 'attachment' }), ['id'], context)).toEqual([])
  })

  it('不认识的类型按已知类型表判断', () => {
    expect(isKnownType('formula')).toBe(true)
    expect(isKnownType('signature')).toBe(false)
  })
})

describe('输入转换', () => {
  it.each([
    ['integer', '42', 42],
    ['integer', ' -7 ', -7],
    ['integer', '1.5', '1.5'],
    ['integer', '9007199254740993', '9007199254740993'],
    ['integer', '', null],
    ['decimal', ' 12.50 ', '12.50'],
    ['decimal', '  ', null],
    ['text', '', null],
    ['text', ' a ', ' a '],
  ] as const)('%s「%s」→ %j', (type, text, expected) => {
    expect(inputToValue(type, text)).toBe(expected)
  })

  it('值转回输入框文本', () => {
    expect(valueToInput(null)).toBe('')
    expect(valueToInput(undefined)).toBe('')
    expect(valueToInput(42)).toBe('42')
    expect(valueToInput('x')).toBe('x')
  })
})

describe('多值引用', () => {
  const field = base({
    type: 'multiReference',
    reference: { objectCode: 'basedata.department', lookupUrl: '/api/basedata/departments/lookup' },
  })

  it('显示 display 里的名称数组，没有时为空数组', () => {
    expect(
      formatFieldValue(field, ['a', 'b'], { ...context, display: { f: ['装配', '总装'] } }),
    ).toEqual(['装配', '总装'])
    expect(formatFieldValue(field, ['a'], context)).toEqual([])
  })

  it('是已知类型', () => {
    expect(isKnownType('multiReference')).toBe(true)
  })
})
