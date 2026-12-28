import { toExportRequest, type FilterCondition, type ListSchema, type SortSpec } from '@mes/shared'
import { ElMessage } from 'element-plus'
import { ref, type Ref } from 'vue'
import type { useI18n } from 'vue-i18n'

import { notifyError } from '@/platform/api/errors'

import type { ExportFn } from './types'

type Translate = ReturnType<typeof useI18n>['t']

/** 导出：按已生效的筛选 / 排序与当前可见列提交导出任务 */
export function useTableExport(options: {
  schema: () => ListSchema
  exportData: () => ExportFn | undefined
  applied: Readonly<Ref<FilterCondition[]>>
  sort: Readonly<Ref<SortSpec[]>>
  columnKeys: () => string[]
  t: Translate
}) {
  const exporting = ref(false)

  async function exportRows(): Promise<void> {
    const exportData = options.exportData()
    if (!exportData) return
    exporting.value = true
    try {
      const result = await exportData(
        toExportRequest(
          options.schema(),
          options.applied.value,
          options.sort.value,
          options.columnKeys(),
        ),
      )
      if (result) {
        ElMessage.success(options.t('ui.kernel.schema_table.export.queued'))
      }
    } catch (error) {
      notifyError(error, options.t)
    } finally {
      exporting.value = false
    }
  }

  return { exporting, exportRows }
}
