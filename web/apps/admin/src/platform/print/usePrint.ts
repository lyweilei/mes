import { isProblemDetails, type PrintTemplateSummaryDto } from '@mes/api-client'
import { ElMessage } from 'element-plus'
import { computed, onBeforeUnmount, ref, type Ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { saveFile } from '@/platform/api/download'
import { notifyError } from '@/platform/api/errors'

/** 同步打印一次的记录数上限：与后端 `Printing:SyncMaxRecords` 默认值一致，配置不同时以后端 422 为准（ADR 0069 #11） */
export const PRINT_SYNC_MAX = 100
/** 后台打印任务的记录数上限：同后端 `Printing:AsyncMaxRecords` 默认值 */
export const PRINT_ASYNC_MAX = 5000
/** 后端「同步打印记录太多」的错误码 */
export const TOO_MANY_RECORDS = 'kernel.print.too_many_records'

const FALLBACK_NAME = 'print.pdf'

/** 默认选中的模板：对象的默认模板，没有默认则第一套（后端按创建顺序返回，与后端省略 templateId 时的选择一致） */
export function pickDefaultTemplate(templates: PrintTemplateSummaryDto[]): string | null {
  return (templates.find((item) => item.isDefault) ?? templates[0])?.id ?? null
}

/**
 * 打印预览与批量打印（FE-302，F-K08）：选模板 → 渲染成 PDF 在页面内预览 → 打印 / 下载；
 * 记录多时改提交后台任务，到任务中心下载。记录与模板的访问权限由后端判定。
 */
export function usePrint(objectCode: Ref<string>, ids: Ref<string[]>) {
  const { t } = useI18n()
  const api = useApi()

  const templates = ref<PrintTemplateSummaryDto[]>([])
  const templateId = ref<string | null>(null)
  const loading = ref(false)
  const failed = ref(false)
  const rendering = ref(false)
  const submitting = ref(false)
  const pdfUrl = ref<string | null>(null)
  const pdfName = ref('')
  const pdfFile = ref<Awaited<ReturnType<typeof api.kernel.renderPrint>> | null>(null)
  /** 后端判定一次同步打印的条数超限（本地上限与后端配置不一致时的兜底） */
  const serverTooMany = ref(false)

  const tooMany = computed(() => ids.value.length > PRINT_SYNC_MAX || serverTooMany.value)
  const overLimit = computed(() => ids.value.length > PRINT_ASYNC_MAX)
  const canPreview = computed(
    () => templateId.value !== null && ids.value.length > 0 && !tooMany.value,
  )

  /** 只采用最后一次的结果：快速换模板、关闭对话框后旧响应不能覆盖 */
  let sequence = 0

  function revoke(): void {
    if (pdfUrl.value) {
      URL.revokeObjectURL(pdfUrl.value)
    }
    pdfUrl.value = null
    pdfFile.value = null
    pdfName.value = ''
  }

  /** 读取该对象的打印模板并选默认；有可预览的内容时直接出预览 */
  async function load(): Promise<void> {
    const mine = ++sequence
    revoke()
    serverTooMany.value = false
    failed.value = false
    loading.value = true
    try {
      const list = await api.kernel.listPrintTemplates(objectCode.value)
      if (mine !== sequence) {
        return
      }
      templates.value = list
      templateId.value = pickDefaultTemplate(list)
    } catch (error) {
      if (mine === sequence) {
        failed.value = true
        templates.value = []
        templateId.value = null
        notifyError(error, t)
      }
      return
    } finally {
      if (mine === sequence) {
        loading.value = false
      }
    }
    if (canPreview.value) {
      await preview()
    }
  }

  /** 用选中的模板渲染选中的记录 */
  async function preview(): Promise<void> {
    if (!canPreview.value) {
      return
    }
    const mine = ++sequence
    rendering.value = true
    try {
      const file = await api.kernel.renderPrint({
        objectCode: objectCode.value,
        templateId: templateId.value,
        ids: ids.value,
      })
      if (mine !== sequence) {
        return
      }
      revoke()
      pdfFile.value = file
      pdfName.value = file.fileName ?? ''
      pdfUrl.value = URL.createObjectURL(file.data)
    } catch (error) {
      if (mine !== sequence) {
        return
      }
      revoke()
      if (isProblemDetails(error) && error.code === TOO_MANY_RECORDS) {
        serverTooMany.value = true
      } else {
        notifyError(error, t)
      }
    } finally {
      if (mine === sequence) {
        rendering.value = false
      }
    }
  }

  /** 换模板：旧预览作废，重新渲染 */
  async function selectTemplate(id: string): Promise<void> {
    templateId.value = id
    revoke()
    ++sequence
    rendering.value = false
    await preview()
  }

  function download(): void {
    if (pdfFile.value) {
      saveFile(pdfFile.value, FALLBACK_NAME)
    }
  }

  /** 提交后台打印任务；成功返回 true */
  async function enqueue(): Promise<boolean> {
    if (templateId.value === null || ids.value.length === 0 || overLimit.value) {
      return false
    }
    submitting.value = true
    try {
      await api.kernel.enqueuePrintJob({
        objectCode: objectCode.value,
        templateId: templateId.value,
        ids: ids.value,
      })
      ElMessage.success(t('ui.kernel.print.queued'))
      return true
    } catch (error) {
      notifyError(error, t)
      return false
    } finally {
      submitting.value = false
    }
  }

  /** 关闭或卸载：作废进行中的请求并释放 PDF */
  function reset(): void {
    ++sequence
    rendering.value = false
    loading.value = false
    revoke()
  }

  onBeforeUnmount(reset)

  return {
    templates,
    templateId,
    loading,
    failed,
    rendering,
    submitting,
    pdfUrl,
    pdfName,
    tooMany,
    overLimit,
    canPreview,
    load,
    preview,
    selectTemplate,
    download,
    enqueue,
    reset,
  }
}
