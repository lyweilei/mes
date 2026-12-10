import listSample from '@contracts/material.list.json'
import type { ListSchema } from '@mes/shared'
import { describe, expect, it } from 'vitest'

import {
  MIN_COLUMN_WIDTH,
  buildColumns,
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

  it('列选择器：默认列在前，其余按 fields 顺序', () => {
    const keys = pickableFields(schema).map((field) => field.key)
    expect(keys.slice(0, schema.columns.length)).toEqual(defaultVisibleKeys(schema))
    expect(keys).toHaveLength(schema.fields.length)
    expect(keys.at(-1)).toBe('ext.drawings')
  })

  it('列定义：名称、宽度、冻结、排序、数值右对齐', () => {
    const columns = buildColumns(schema, ['ext.safety_stock', 'code', 'spec', 'status'], t)
    expect(columns.map((column) => column.key)).toEqual([
      'code',
      'spec',
      'status',
      'ext.safety_stock',
    ])
    expect(columns[0]).toMatchObject({
      title: 't:field.basedata.material.code',
      width: 140,
      fixed: 'left',
      sortable: true,
      align: 'left',
    })
    expect(columns[1]).toMatchObject({ title: '规格', sortable: false })
    expect(columns[3]).toMatchObject({ width: undefined, fixed: undefined, align: 'right' })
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
