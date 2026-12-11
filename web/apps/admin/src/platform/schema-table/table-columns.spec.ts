import listSample from '@contracts/material.list.json'
import type { ListSchema } from '@mes/shared'
import { describe, expect, it } from 'vitest'

import {
  MIN_COLUMN_WIDTH,
  buildColumns,
  defaultColumns,
  defaultVisibleKeys,
  fromTableSort,
  operatorLabelKey,
  pickableFields,
  toTableSort,
} from './table-columns'

const schema = listSample as unknown as ListSchema
const t = (key: string) => `t:${key}`

describe('table-columns', () => {
  it('默认可见列按 Schema columns 顺序，忽略不存在的字段', () => {
    const custom = { ...schema, columns: [...schema.columns, { key: 'ext.removed' }] }
    expect(defaultVisibleKeys(custom)).toEqual(schema.columns.map((column) => column.key))
  })

  it('默认列带宽度与冻结', () => {
    expect(defaultColumns(schema)[0]).toEqual({ key: 'code', width: 140, fixed: 'left' })
  })

  it('列选择器：默认列在前，其余按 fields 顺序', () => {
    const keys = pickableFields(schema).map((field) => field.key)
    expect(keys.slice(0, schema.columns.length)).toEqual(defaultVisibleKeys(schema))
    expect(keys).toHaveLength(schema.fields.length)
    expect(keys.at(-1)).toBe('ext.drawings')
  })

  it('列定义：名称、宽度、冻结、排序、数值右对齐', () => {
    const columns = buildColumns(
      schema,
      [
        { key: 'ext.safety_stock' },
        { key: 'code', width: 140, fixed: 'left' },
        { key: 'spec' },
        { key: 'status' },
      ],
      t,
    )
    // 顺序以给定的列为准；不存在与重复的列被丢弃
    expect(columns.map((column) => column.key)).toEqual([
      'ext.safety_stock',
      'code',
      'spec',
      'status',
    ])
    expect(columns[1]).toMatchObject({
      title: 't:field.basedata.material.code',
      width: 140,
      fixed: 'left',
      sortable: true,
      align: 'left',
    })
    expect(columns[2]).toMatchObject({ title: '规格', sortable: false })
    expect(columns[0]).toMatchObject({ width: undefined, fixed: undefined, align: 'right' })
    expect(MIN_COLUMN_WIDTH).toBeGreaterThan(0)
  })

  it('排序换算', () => {
    expect(toTableSort([{ field: 'code', direction: 'desc' }])).toEqual({
      field: 'code',
      order: 'desc',
    })
    expect(toTableSort([])).toBeUndefined()
    expect(fromTableSort('name', 'asc')).toEqual([{ field: 'name', direction: 'asc' }])
    expect(fromTableSort('name', null)).toEqual([])
  })

  it('运算符资源键为蛇形', () => {
    expect(operatorLabelKey('isNotEmpty')).toBe('enum.kernel.filter_operator.is_not_empty')
    expect(operatorLabelKey('eq')).toBe('enum.kernel.filter_operator.eq')
  })
})
