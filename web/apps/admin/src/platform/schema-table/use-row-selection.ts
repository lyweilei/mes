import type { RecordData } from '@mes/shared'
import type { VxeTableInstance } from 'vxe-table'
import type { Ref } from 'vue'

/** 表格勾选：跨页保留、按 ID 汇总给使用方；增强表格的序号勾选框也走这里 */
export function useRowSelection(
  grid: Readonly<Ref<VxeTableInstance | null>>,
  emitChange: (ids: string[]) => void,
) {
  /**
   * 勾选变化：当前页的勾选（getCheckboxRecords）与 reserve 保留的其他页勾选合并后按 ID 去重给出。
   * getCheckboxRecords(true) 只含当前已加载的数据，翻页前的勾选在 getCheckboxReserveRecords 里。
   */
  function selectedRows(): RecordData[] {
    const records = [
      ...(grid.value?.getCheckboxReserveRecords(true) ?? []),
      ...(grid.value?.getCheckboxRecords(true) ?? []),
    ] as RecordData[]
    return [...new Map(records.map((record) => [record.id, record])).values()]
  }

  function onSelectionChange(): void {
    emitChange(selectedRows().map((record) => record.id))
  }

  function clearSelection(): void {
    // clearCheckboxRow 只清当前已加载的行，其他页保留的勾选要单独清
    void grid.value?.clearCheckboxRow()
    void grid.value?.clearCheckboxReserve()
    emitChange([])
  }

  function toggleRow(row: RecordData, checked: boolean): void {
    void grid.value?.setCheckboxRow(row, checked).then(onSelectionChange)
  }

  function toggleAll(checked: boolean): void {
    void grid.value?.setAllCheckboxRow(checked).then(onSelectionChange)
  }

  return { selectedRows, onSelectionChange, clearSelection, toggleRow, toggleAll }
}
