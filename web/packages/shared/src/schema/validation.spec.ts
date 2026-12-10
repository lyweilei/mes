import { describe, expect, it } from 'vitest'

import { readSample } from './test-samples'
import type { FieldError, FormFieldSchema, FormSchema, JsonValue, RecordData } from './types'
import { codePointLength, isEmptyValue, validateField, validateFormValues } from './validation'

interface ValidationCase {
  name: string
  field: FormFieldSchema
  value: JsonValue
  original?: JsonValue
  error: { code: string; args?: Record<string, JsonValue> } | null
}

// 契约 §4.3：与后端共用 docs/contracts/samples/validation-cases.json
const { cases } = readSample<{ cases: ValidationCase[] }>('validation-cases.json')

describe('前后端共用的校验用例', () => {
  it('用例名称不重复', () => {
    expect(new Set(cases.map((c) => c.name)).size).toBe(cases.length)
  })

  it.each(cases.map((c) => [c.name, c] as const))('%s', (_, c) => {
    const options = 'original' in c ? { original: c.original } : {}
    const expected: FieldError | null = c.error
      ? { field: c.field.key, code: c.error.code, messageKey: c.error.code, ...pickArgs(c.error) }
      : null

    expect(validateField(c.field, c.value, options)).toEqual(expected)
  })
})

function pickArgs(error: { args?: Record<string, JsonValue> }) {
  return error.args ? { args: error.args } : {}
}

describe('validateFormValues', () => {
  const schema = readSample<FormSchema>('material.form.json')
  const record = readSample<RecordData>('material.record.json')

  it('样例记录原样保存时没有错误（含保留的停用选项）', () => {
    expect(validateFormValues(schema, record.values, record.values)).toEqual([])
  })

  it('按字段键路径取值，逐字段报告第一条错误', () => {
    const values = structuredClone(record.values)
    values.name = ' '
    const ext = values.ext as Record<string, JsonValue>
    ext.customer_part_no = 'CP-12345678901234567890'
    ext.safety_stock = '1.2345'

    expect(validateFormValues(schema, values, record.values)).toEqual([
      { field: 'name', code: 'validation.required', messageKey: 'validation.required' },
      {
        field: 'ext.customer_part_no',
        code: 'validation.max_length',
        messageKey: 'validation.max_length',
        args: { max: 20 },
      },
      {
        field: 'ext.safety_stock',
        code: 'validation.decimal_scale',
        messageKey: 'validation.decimal_scale',
        args: { scale: 3 },
      },
    ])
  })

  it('新建时停用选项不可选', () => {
    const values = structuredClone(record.values)
    expect(validateFormValues(schema, values)).toEqual([
      {
        field: 'ext.surface_treatment',
        code: 'validation.option_invalid',
        messageKey: 'validation.option_invalid',
      },
    ])
  })
})

describe('工具函数', () => {
  it.each([
    [null, true],
    [undefined, true],
    ['', true],
    ['  ', true],
    [[], true],
    ['0', false],
    [0, false],
    [false, false],
    [['a'], false],
  ] as const)('isEmptyValue(%j) = %s', (value, expected) => {
    expect(isEmptyValue(value as JsonValue | undefined)).toBe(expected)
  })

  it('codePointLength 按码点计数', () => {
    expect(codePointLength('a😀𠀀')).toBe(3)
  })

  it('非法正则不报错（由 Schema 检查器报告）', () => {
    const field: FormFieldSchema = {
      key: 'f',
      type: 'text',
      source: 'system',
      label: 'x',
      rules: { pattern: '(' },
    }
    expect(validateField(field, 'abc')).toBeNull()
  })
})
