import listSample from '@contracts/material.list.json'
import type { ListSchema } from '@mes/shared'
import { describe, expect, it } from 'vitest'

import { defaultColumns } from './table-columns'
import { reconcileView } from './table-view'

const schema = listSample as unknown as ListSchema

describe('reconcileView', () => {
  it('丢弃不存在的列、不可筛选的条件、不可排序的排序，保留宽度与冻结', () => {
    const view = reconcileView(schema, {
      columns: [
        { key: 'code', width: 200, fixed: 'right' },
        { key: 'ext.removed' },
        { key: 'code' },
      ],
      filters: [
        { field: 'code', operator: 'eq', value: 'A' },
        { field: 'ext.removed', operator: 'eq', value: 'B' },
        { field: 'spec', operator: 'eq', value: 'C' },
      ],
      sort: [
        { field: 'code', direction: 'asc' },
        { field: 'spec', direction: 'desc' },
      ],
    })

    expect(view.columns).toEqual([{ key: 'code', width: 200, fixed: 'right' }])
    // 规格可筛选但不可排序
    expect(view.filters.map((f) => f.field)).toEqual(['code', 'spec'])
    expect(view.sort.map((s) => s.field)).toEqual(['code'])
  })

  it('一列都不剩时退回默认列', () => {
    const view = reconcileView(schema, { columns: [{ key: 'ext.removed' }] })
    expect(view.columns).toEqual(defaultColumns(schema))
    expect(view.filters).toEqual([])
  })
})
