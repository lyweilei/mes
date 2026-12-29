import type { RecordData } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ref, type Ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { notifyError } from '@/platform/api/errors'

interface Options {
  /** 文案键前缀，见 SfListPage */
  prefix: string
  selectedIds: Ref<string[]>
  removeRecord: () => ((id: string) => Promise<unknown>) | undefined
  recordCode: (row: RecordData) => string
  reload: () => Promise<void> | undefined
  clearSelection: () => void
}

/** 单条 / 批量删除：二次确认、逐条执行、部分失败提示，成功后刷新并清除选择。 */
export function useListDelete(options: Options) {
  const { t } = useI18n()
  const deleting = ref(false)

  async function confirmRemove(row?: RecordData): Promise<void> {
    const removeRecord = options.removeRecord()
    const ids = row ? [row.id] : [...options.selectedIds.value]
    if (!removeRecord || !ids.length || deleting.value) return
    const confirmed = await ElMessageBox.confirm(
      row
        ? t(`${options.prefix}.delete_confirm`, { code: options.recordCode(row) })
        : t(`${options.prefix}.batch.delete`, { count: ids.length }),
      {
        type: 'warning',
        confirmButtonText: t('common.action.delete'),
        cancelButtonText: t('common.action.cancel'),
      },
    ).then(
      () => true,
      () => false,
    )
    if (!confirmed) return
    deleting.value = true
    let done = 0
    try {
      for (const id of ids) {
        await removeRecord(id)
        done++
      }
      ElMessage.success(t('common.message.deleted'))
    } catch (error) {
      if (done) ElMessage.warning(t(`${options.prefix}.batch.partial`, { done, count: ids.length }))
      notifyError(error, t)
    } finally {
      deleting.value = false
      if (done) {
        if (!row || options.selectedIds.value.includes(row.id)) options.clearSelection()
        await options.reload()
      }
    }
  }

  return { deleting, confirmRemove }
}
