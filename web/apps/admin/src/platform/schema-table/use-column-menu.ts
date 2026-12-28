import type { ListColumn, SortSpec } from '@mes/shared'
import type { Ref, ShallowRef } from 'vue'

export type HeaderCommand = 'hide' | 'asc' | 'desc' | 'freeze'

/** 表头菜单（隐藏列 / 排序 / 冻结至该列）对列设置与排序的修改 */
export function useColumnMenu(state: {
  columnSettings: Ref<ListColumn[]>
  sort: ShallowRef<SortSpec[]>
  page: Ref<number>
  load: () => Promise<void>
}) {
  /** 该列当前的排序方向（表头显示箭头） */
  function sortDirection(key: string): 'asc' | 'desc' | null {
    const current = state.sort.value[0]
    return current?.field === key ? current.direction : null
  }

  /** 该列是否是最后一个左冻结列（此时再选「冻结至该列」为取消冻结） */
  function isFreezeBoundary(key: string): boolean {
    const columns = state.columnSettings.value
    return columns.findLast((column) => column.fixed === 'left')?.key === key
  }

  function freezeTo(key: string): void {
    const columns = state.columnSettings.value
    const index = columns.findIndex((column) => column.key === key)
    const unfreeze = isFreezeBoundary(key)
    state.columnSettings.value = columns.map((column, i) => {
      if (column.fixed === 'right') return column
      const next: ListColumn = { key: column.key, width: column.width }
      return !unfreeze && i <= index ? { ...next, fixed: 'left' } : next
    })
  }

  function onHeaderCommand(key: string, command: HeaderCommand): void {
    if (command === 'hide') {
      state.columnSettings.value = state.columnSettings.value.filter((column) => column.key !== key)
    } else if (command === 'freeze') {
      freezeTo(key)
    } else {
      state.sort.value = [{ field: key, direction: command }]
      state.page.value = 1
      void state.load()
    }
  }

  return { sortDirection, isFreezeBoundary, onHeaderCommand }
}
