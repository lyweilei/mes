/**
 * 列表列与排序的换算（契约 §5.2、§7.3）：Schema 的默认列、列选择器的可见列、vxe-table 的列定义与排序状态。
 */
import {
  effectiveType,
  type FilterOperator,
  type ListFieldSchema,
  type ListSchema,
  type SortSpec,
} from '@mes/shared'

import { fieldLabel, type Translate } from '@/platform/schema-form/field-text'

/** 未指定宽度时的最小列宽（像素） */
export const MIN_COLUMN_WIDTH = 120

/** 右对齐的数值类型 */
const NUMERIC_TYPES = new Set(['integer', 'decimal'])

export interface TableColumn {
  key: string
  field: ListFieldSchema
  title: string
  width?: number
  fixed?: 'left' | 'right'
  sortable: boolean
  align: 'left' | 'right'
}

/** 默认可见列：Schema `columns` 中引用了存在字段的那些，按其顺序 */
export function defaultVisibleKeys(schema: ListSchema): string[] {
  const keys = new Set(schema.fields.map((field) => field.key))
  return schema.columns.map((column) => column.key).filter((key) => keys.has(key))
}

/** 列选择器中的全部字段：默认列在前（按默认顺序），其余按 `fields` 顺序 */
export function pickableFields(schema: ListSchema): ListFieldSchema[] {
  const fields = new Map(schema.fields.map((field) => [field.key, field]))
  const ordered = defaultVisibleKeys(schema).map((key) => fields.get(key) as ListFieldSchema)
  const rest = schema.fields.filter((field) => !ordered.includes(field))
  return [...ordered, ...rest]
}

/** 可见列的定义，按列选择器顺序；宽度与冻结取 Schema 默认列的设置 */
export function buildColumns(
  schema: ListSchema,
  visibleKeys: readonly string[],
  t: Translate,
): TableColumn[] {
  const settings = new Map(schema.columns.map((column) => [column.key, column]))
  const visible = new Set(visibleKeys)
  return pickableFields(schema)
    .filter((field) => visible.has(field.key))
    .map((field) => {
      const setting = settings.get(field.key)
      return {
        key: field.key,
        field,
        title: fieldLabel(t, field),
        width: setting?.width ?? undefined,
        fixed: setting?.fixed ?? undefined,
        sortable: field.sortable === true,
        align: NUMERIC_TYPES.has(effectiveType(field)) ? 'right' : 'left',
      }
    })
}

/** vxe-table 的排序状态（单列排序） */
export interface TableSort {
  field: string
  order: 'asc' | 'desc'
}

/** 表头显示的初始排序：Schema 默认排序的第一项 */
export function toTableSort(sort: readonly SortSpec[]): TableSort | undefined {
  const [first] = sort
  return first ? { field: first.field, order: first.direction } : undefined
}

/** 用户点击表头排序后的请求排序；取消排序时为空（后端按 defaultSort，契约 §7.3） */
export function fromTableSort(field: string, order: string | null | undefined): SortSpec[] {
  return order === 'asc' || order === 'desc' ? [{ field, direction: order }] : []
}

/** 运算符名称的资源键：`enum.kernel.filter_operator.<蛇形>`（资源键全小写，05 规范 §2） */
export function operatorLabelKey(operator: FilterOperator): string {
  return `enum.kernel.filter_operator.${operator.replace(/[A-Z]/g, (c) => `_${c.toLowerCase()}`)}`
}
