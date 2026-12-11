/**
 * 视图应用（契约 §5.3）：视图里引用了已被删除或当前用户不可见的字段时，静默丢弃那些列、条件和排序，
 * 其余照常生效；一列都不剩时退回默认列。
 */
import type { FilterCondition, ListSchema, SortSpec } from '@mes/shared'

import { defaultColumns } from './table-columns'
import type { ViewSnapshot } from './types'

export function reconcileView(
  schema: ListSchema,
  view: {
    columns: ViewSnapshot['columns']
    filters?: FilterCondition[] | null
    sort?: SortSpec[] | null
  },
): ViewSnapshot {
  const fields = new Map(schema.fields.map((field) => [field.key, field]))
  const seen = new Set<string>()
  const columns = view.columns.filter((column) => {
    const keep = fields.has(column.key) && !seen.has(column.key)
    seen.add(column.key)
    return keep
  })
  return {
    columns: columns.length > 0 ? columns.map((c) => ({ ...c })) : defaultColumns(schema),
    filters: (view.filters ?? []).filter((filter) => fields.get(filter.field)?.filterable === true),
    sort: (view.sort ?? []).filter((item) => fields.get(item.field)?.sortable === true),
  }
}
