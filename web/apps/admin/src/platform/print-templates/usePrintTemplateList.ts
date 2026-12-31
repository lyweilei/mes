// 「编辑打印模板」对话框里的模板列表（FE-323）：加载、复制、设为默认、删除；每个对象最多 50 个模板（含系统模板）。
import type { PrintTemplateSummaryDto } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef, type Ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

/** 每个对象的模板数量上限（含系统模板），与后端 `MaxTemplatesPerObject` 一致 */
export const MAX_TEMPLATES = 50

export function usePrintTemplateList(objectCode: Ref<string>) {
  const { t } = useI18n()
  const api = useApi()

  const templates = shallowRef<PrintTemplateSummaryDto[]>([])
  const loading = ref(false)
  const failed = ref(false)
  const busy = ref(false)
  let sequence = 0

  const atLimit = computed(() => templates.value.length >= MAX_TEMPLATES)
  const systemTemplates = computed(() => templates.value.filter((item) => item.isSystem))

  async function load(): Promise<void> {
    const current = ++sequence
    loading.value = true
    failed.value = false
    try {
      const list = await api.kernel.listPrintTemplates(objectCode.value)
      if (current === sequence) {
        templates.value = list
      }
    } catch (error) {
      if (current === sequence) {
        failed.value = true
        notifyError(error, t)
      }
    } finally {
      if (current === sequence) {
        loading.value = false
      }
    }
  }

  /** 做一件会改动模板的事，成功后重新加载列表；失败提示后返回 `false` */
  async function act(work: () => Promise<unknown>, done?: string): Promise<boolean> {
    busy.value = true
    try {
      await work()
      if (done) {
        ElMessage.success(done)
      }
      await load()
      return true
    } catch (error) {
      notifyError(error, t)
      return false
    } finally {
      busy.value = false
    }
  }

  /** 复制（系统模板只能复制）；名称由后端取「原名 副本」 */
  const copy = (id: string): Promise<boolean> =>
    act(() => api.kernel.copyPrintTemplate(id, {}), t('ui.kernel.print_templates.copied'))

  const setDefault = (id: string): Promise<boolean> =>
    act(() => api.kernel.setDefaultPrintTemplate(id))

  async function remove(item: PrintTemplateSummaryDto): Promise<boolean> {
    const confirmed = await ElMessageBox.confirm(
      t('ui.kernel.print_design.delete_confirm', { name: item.name }),
      {
        type: 'warning',
        confirmButtonText: t('common.action.delete'),
        cancelButtonText: t('common.action.cancel'),
      },
    ).then(
      () => true,
      () => false,
    )
    return confirmed
      ? act(() => api.kernel.deletePrintTemplate(item.id), t('common.message.deleted'))
      : false
  }

  return {
    templates,
    loading,
    failed,
    busy,
    atLimit,
    systemTemplates,
    load,
    copy,
    setDefault,
    remove,
  }
}
