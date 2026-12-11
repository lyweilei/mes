import { describe, expect, it } from 'vitest'

import { readSample } from './test-samples'
import type { FormSchema, RecordData } from './types'
import { cloneJson, createFormValues, getFieldValue, setFieldValue, toSaveRequest } from './values'

const schema = readSample<FormSchema>('material.form.json')
const record = readSample<RecordData>('material.record.json')

describe('字段值路径', () => {
  it('预置字段在顶层，自定义字段在 ext 下', () => {
    expect(getFieldValue(record.values, 'code')).toBe('M-0001')
    expect(getFieldValue(record.values, 'ext.customer_part_no')).toBe('CP-778')
  })

  it('路径不存在时为 undefined', () => {
    expect(getFieldValue({}, 'ext.customer_part_no')).toBeUndefined()
    expect(getFieldValue({ ext: 'x' }, 'ext.customer_part_no')).toBeUndefined()
  })

  it('写值时创建缺少的 ext 对象', () => {
    const values = {}
    setFieldValue(values, 'ext.colors', ['red'])
    setFieldValue(values, 'name', 'A')
    expect(values).toEqual({ name: 'A', ext: { colors: ['red'] } })
  })

  it('写值时覆盖非对象的中间值', () => {
    const values = { ext: null }
    setFieldValue(values, 'ext.remark', 'x')
    expect(values).toEqual({ ext: { remark: 'x' } })
  })
})

describe('cloneJson', () => {
  it('可以拷贝响应式代理', () => {
    const proxy = new Proxy({ a: { b: [1] } }, {})
    const copy = cloneJson(proxy)
    expect(copy).toEqual({ a: { b: [1] } })
    expect(copy.a).not.toBe(proxy.a)
  })
})

describe('createFormValues', () => {
  it('编辑时为记录值的副本', () => {
    const values = createFormValues(schema, record)
    expect(values).toEqual(record.values)
    expect(values).not.toBe(record.values)
    expect(values.ext).not.toBe(record.values.ext)
  })

  it('新建时填入默认值', () => {
    const values = createFormValues({ ...schema, mode: 'create' })
    expect(values).toEqual({
      materialType: 'purchased',
      ext: { safety_stock: '0', is_key_part: false },
    })
  })

  it('新建时已有值优先于默认值', () => {
    const values = createFormValues(
      { ...schema, mode: 'create' },
      { values: { materialType: 'self_made' } },
    )
    expect(values.materialType).toBe('self_made')
  })

  it('默认值为 null 等同没有默认值（后端对空值输出 null）', () => {
    const withNulls = {
      ...schema,
      mode: 'create' as const,
      fields: schema.fields.map((field) => ({ ...field, defaultValue: null })),
    }
    expect(createFormValues(withNulls)).toEqual({})
  })

  it('编辑时不填默认值', () => {
    expect(createFormValues(schema)).toEqual({})
  })
})

describe('toSaveRequest', () => {
  it('提交全部字段（含只读、隐藏），不提交计算字段', () => {
    const request = toSaveRequest(schema, record.values, record.version)
    const ext = request.values.ext as Record<string, unknown>

    expect(request.version).toBe(3)
    expect(request.values.code).toBe('M-0001')
    expect(ext.legacy_code).toBe('OLD-88')
    expect(ext).not.toHaveProperty('unit_weight_kg')
  })

  it('不提交表单之外的值；新建时省略 version', () => {
    const request = toSaveRequest(schema, { name: 'A', unknown: 1, ext: { other: 2 } })
    expect(request).toEqual({ values: { name: 'A' } })
  })
})
