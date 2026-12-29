import type { ListColumn, SortSpec } from '@mes/shared'
import type { Ref, ShallowRef } from 'vue'

export type HeaderCommand = 'hide' | 'asc' | 'desc' | 'freeze'

/** 表头菜单（隐藏列 / 排序 / 冻结至该列）对列设置与排序的修改 */
export function useColumnMenu(state: {
  columnSettings: Ref<ListColumn[]>
  sort: ShallowRef<SortSpec[]>
  page: Ref<number>
  load: () => Promise<void>
  /** 列设置被表头菜单改动后的保存（个人偏好）；不给则只改内存 */
  commit?: (next: ListColumn[]) => void
}) {
  const setColumns = (next: ListColumn[]) => {
    state.columnSettings.value = next
    state.commit?.(next)
  }
  /** 该列当前的排序方向（表头显示箭头） */
  function sortDirection(key: string): 'asc' | 'desc' | null {
    return state.sort.value.find((item) => item.field === key)?.direction ?? null
  }

  /** 该列是否是最后一个左冻结列（此时再选「冻结至该列」为取消冻结） */
  function isFreezeBoundary(key: string): boolean {
    const columns = state.columnSettings.value
    for (let i = columns.length - 1; i >= 0; i--) {
      const column = columns[i]
      if (column?.fixed === 'left') return column.key === key
    }
    return false
  }

  function freezeTo(key: string): void {
    const columns = state.columnSettings.value
    const index = columns.findIndex((column) => column.key === key)
    const unfreeze = isFreezeBoundary(key)
    setColumns(
      columns.map((column, i) => {
        if (column.fixed === 'right') return column
        const next: ListColumn = { key: column.key, width: column.width }
        return !unfreeze && i <= index ? { ...next, fixed: 'left' } : next
      }),
    )
  }

  function onHeaderCommand(key: string, command: HeaderCommand): void {
    if (command === 'hide') {
      setColumns(state.columnSettings.value.filter((column) => column.key !== key))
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
