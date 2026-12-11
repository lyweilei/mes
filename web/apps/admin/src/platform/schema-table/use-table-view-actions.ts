import {
  buildFilters,
  type FieldError,
  type FilterCondition,
  type FilterDraft,
  type ListColumn,
  type ListSchema,
  type SortSpec,
} from '@mes/shared'
import type { Ref, ShallowRef } from 'vue'

import { defaultColumns } from './table-columns'
import { reconcileView } from './table-view'
import type { SavedView, ViewSnapshot } from './types'

/** 视图相关的表格状态（由 SfTable 持有） */
export interface TableViewState {
  drafts: ShallowRef<FilterDraft[]>
  draftErrors: ShallowRef<(FieldError | null)[]>
  applied: ShallowRef<FilterCondition[]>
  sort: ShallowRef<SortSpec[]>
  page: Ref<number>
  columnSettings: Ref<ListColumn[]>
  tableKey: Ref<number>
}

/** 视图的取得与应用（F-K03、契约 §5.3）：快照当前列 / 筛选 / 排序，应用已保存视图，记录表头拖拽的列宽 */
export function useTableViewActions(
  schema: () => ListSchema,
  state: TableViewState,
  load: () => Promise<void>,
) {
  /** 当前视图内容；筛选条件有误时显示错误并返回 null */
  function snapshot(): ViewSnapshot | null {
    const { filters, errors } = buildFilters(schema(), state.drafts.value)
    state.draftErrors.value = errors
    if (errors.some((error) => error !== null)) {
      return null
    }
    return {
      columns: state.columnSettings.value.map((column) => ({ ...column })),
      filters,
      sort: [...state.sort.value],
    }
  }

  /** 应用视图（`null` 为默认视图）：已不存在的字段静默丢弃 */
  function applyView(view: SavedView | null): void {
    const current = schema()
    const next: ViewSnapshot = view
      ? reconcileView(current, view)
      : { columns: defaultColumns(current), filters: [], sort: [...(current.defaultSort ?? [])] }
    state.columnSettings.value = next.columns
    state.drafts.value = next.filters.map(({ field, operator, value }) => ({
      field,
      operator,
      value,
    }))
    state.draftErrors.value = []
    state.applied.value = next.filters
    state.sort.value = next.sort
    state.page.value = 1
    state.tableKey.value++
    void load()
  }

  /** 表头拖拽改变列宽后记入列设置（保存视图时一并保存） */
  function onColumnResize({ column }: { column: { field: string; renderWidth: number } }): void {
    const width = Math.round(column.renderWidth)
    state.columnSettings.value = state.columnSettings.value.map((item) =>
      item.key === column.field ? { ...item, width } : item,
    )
  }

  return { snapshot, applyView, onColumnResize }
}
