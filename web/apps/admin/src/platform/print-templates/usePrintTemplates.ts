import {
  isProblemDetails,
  type PrintFieldsDto,
  type PrintLayoutV2,
  type PrintObjectDto,
  type PrintTemplateDto,
  type PrintTemplateSummaryDto,
} from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, onBeforeUnmount, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'
import { countPdfPages } from '@/platform/print-designer/pdf-pages'
import { emptyLayoutV2, MAX_TEMPLATE_NAME_LENGTH } from '@/platform/print-designer/layout-ops'

const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'

/** 页面上正在编辑的模板；`version` 为 `null` 表示尚未保存 */
export interface PrintTemplateDraft {
  name: string
  isDefault: boolean
  layout: PrintLayoutV2
  version: number | null
  /** 旧版模板且无法自动转换：版面是空白的，需在设计器里重新设计后保存 */
  legacy: boolean
  /** 系统模板不可编辑 */
  system: boolean
}

const emptyDraft = (): PrintTemplateDraft => ({
  name: '',
  isDefault: false,
  layout: emptyLayoutV2(),
  version: null,
  legacy: false,
  system: false,
})

/**
 * 打印模板设置页的状态与动作（FE-301）：选可打印对象 → 该对象的字段与模板 → 选择 / 新增 / 保存 / 删除 / 预览。
 * 保存带 `version`，409 时提示并可重新加载；前后端的字段错误按同一路径（`name`、`layout.elements[0].width`）回填。
 */
export function usePrintTemplates(options: { objectCode?: string } = {}) {
  const { t, te } = useI18n()
  const api = useApi()

  const objects = shallowRef<PrintObjectDto[]>([])
  const objectCode = ref<string | null>(options.objectCode ?? null)
  const fields = shallowRef<PrintFieldsDto>({ objectCode: '', fields: [], details: [] })
  const templates = shallowRef<PrintTemplateSummaryDto[]>([])
  /** 选中的模板；`null` 表示正在新建 */
  const selectedId = ref<string | null>(null)
  const draft = ref<PrintTemplateDraft>(emptyDraft())
  const errorList = ref<FieldError[]>([])
  /** 加载或保存时的草稿快照，用来判断有没有未保存的改动 */
  const baseline = ref('')
  const snapshot = (): string =>
    JSON.stringify({
      name: draft.value.name,
      isDefault: draft.value.isDefault,
      layout: draft.value.layout,
    })
  const dirty = computed(() => snapshot() !== baseline.value)
  const loading = ref(false)
  const failed = ref(false)
  const saving = ref(false)
  const previewing = ref(false)
  const previewUrl = ref<string | null>(null)
  const previewPages = ref<number | null>(null)

  /** 只采用最后一次加载的结果（快速切换对象时旧响应可能后到） */
  let sequence = 0

  /** 版面相关的错误（名称之外的都算；后端可能带或不带 `layout.` 前缀，统一去掉，与设计器的路径一致） */
  const layoutErrors = computed(() =>
    errorList.value
      .filter((item) => item.field !== 'name')
      .map((item) => ({ ...item, field: item.field.replace(/^layout\.?/, '') || 'elements' })),
  )
  const nameError = computed(() => {
    const item = errorList.value.find((error) => error.field === 'name')
    return item ? t(item.messageKey, (item.args ?? {}) as Record<string, JsonValue>) : undefined
  })

  const objectLabel = (code: string): string =>
    te(`ui.${code}.title`) ? t(`ui.${code}.title`) : code

  function apply(dto: PrintTemplateDto): void {
    selectedId.value = dto.id
    draft.value = {
      name: dto.name,
      isDefault: dto.isDefault,
      layout: dto.layout ? structuredClone(dto.layout) : emptyLayoutV2(),
      version: dto.version,
      legacy: dto.isLegacy,
      system: dto.isSystem,
    }
    errorList.value = []
    baseline.value = snapshot()
  }

  function startCreate(): void {
    selectedId.value = null
    draft.value = emptyDraft()
    errorList.value = []
    baseline.value = snapshot()
  }

  async function loadObject(keep: string | null = null): Promise<void> {
    const code = objectCode.value
    if (code === null) {
      return
    }
    const current = ++sequence
    loading.value = true
    failed.value = false
    try {
      const [fieldList, templateList] = await Promise.all([
        api.kernel.getPrintFields(code),
        api.kernel.listPrintTemplates(code),
      ])
      const target = templateList.find((item) => item.id === keep) ?? templateList[0]
      const detail = target ? await api.kernel.getPrintTemplate(target.id) : null
      if (current !== sequence) {
        return
      }
      fields.value = fieldList
      templates.value = templateList
      if (detail) {
        apply(detail)
      } else {
        startCreate()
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

  /** 在固定对象上打开某个模板（`null` 为新建）：对话框里的全屏设计器用 */
  async function open(id: string | null): Promise<void> {
    const code = objectCode.value
    if (code === null) {
      return
    }
    const current = ++sequence
    loading.value = true
    failed.value = false
    try {
      const [fieldList, dto] = await Promise.all([
        api.kernel.getPrintFields(code),
        id === null ? null : api.kernel.getPrintTemplate(id),
      ])
      if (current !== sequence) {
        return
      }
      fields.value = fieldList
      if (dto) {
        apply(dto)
      } else {
        startCreate()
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

  async function load(): Promise<void> {
    failed.value = false
    try {
      if (objects.value.length === 0 && options.objectCode === undefined) {
        objects.value = await api.kernel.listPrintObjects()
        objectCode.value = objects.value[0]?.code ?? null
      }
    } catch (error) {
      failed.value = true
      notifyError(error, t)
      return
    }
    await loadObject()
  }

  async function select(id: string): Promise<void> {
    const current = ++sequence
    loading.value = false
    try {
      const dto = await api.kernel.getPrintTemplate(id)
      if (current === sequence) {
        apply(dto)
      }
    } catch (error) {
      if (current === sequence) {
        notifyError(error, t)
      }
    }
  }

  /** 用户点「新增模板」：使进行中的加载 / 选择作废，再清空为新草稿 */
  function newTemplate(): void {
    sequence++
    loading.value = false
    startCreate()
  }

  /** 前端先校验，与后端同路径；通过后返回 `true` */
  function validate(): boolean {
    const errors: FieldError[] = []
    const name = draft.value.name.trim()
    if (!name) {
      errors.push(fieldError('name', 'validation.required'))
    } else if ([...name].length > MAX_TEMPLATE_NAME_LENGTH) {
      errors.push(fieldError('name', 'validation.max_length', { max: MAX_TEMPLATE_NAME_LENGTH }))
    }
    errorList.value = errors
    return errors.length === 0
  }

  async function save(): Promise<void> {
    const code = objectCode.value
    if (code === null || !validate()) {
      return
    }
    saving.value = true
    // 保存期间用户若切换了模板 / 对象 / 新增，保存结果不得覆盖他当前的草稿
    const navigation = sequence
    // 保存期间继续编辑的内容不得被保存结果覆盖：用提交时的快照比较
    const submitted = JSON.stringify(draft.value)
    try {
      const request = {
        name: draft.value.name.trim(),
        isDefault: draft.value.isDefault,
        layout: draft.value.layout,
      }
      const id = selectedId.value
      const saved =
        id === null
          ? await api.kernel.createPrintTemplate(code, request)
          : await api.kernel.updatePrintTemplate(id, { ...request, version: draft.value.version })
      ElMessage.success(t('common.message.saved'))
      if (navigation !== sequence) {
        await refreshTemplates(code)
      } else if (JSON.stringify(draft.value) === submitted) {
        await loadObject(saved.id)
      } else {
        // 保存期间又改了：保留新的编辑，只接上已保存模板的身份与版本，之后保存按它更新
        selectedId.value = saved.id
        draft.value = { ...draft.value, version: saved.version }
        await refreshTemplates(code)
      }
    } catch (error) {
      if (navigation === sequence) {
        await onSaveFailed(error)
      } else {
        notifyError(error, t)
      }
    } finally {
      saving.value = false
    }
  }

  /** 只刷新模板列表；请求返回时用户已切换对象或导航则丢弃 */
  async function refreshTemplates(code: string): Promise<void> {
    const generation = sequence
    const list = await api.kernel.listPrintTemplates(code)
    if (generation === sequence && objectCode.value === code) {
      templates.value = list
    }
  }

  async function onSaveFailed(error: unknown): Promise<void> {
    if (isProblemDetails(error) && error.errors && error.errors.length > 0) {
      errorList.value = error.errors as FieldError[]
    }
    if (isProblemDetails(error) && error.code === CONCURRENCY_CONFLICT && selectedId.value) {
      const reload = await ElMessageBox.confirm(errorText(error, t), {
        type: 'warning',
        confirmButtonText: t('common.action.reload'),
        cancelButtonText: t('common.action.cancel'),
      }).then(
        () => true,
        () => false,
      )
      if (reload) {
        await loadObject(selectedId.value)
      }
      return
    }
    notifyError(error, t)
  }

  async function remove(): Promise<void> {
    const id = selectedId.value
    if (id === null) {
      return
    }
    const confirmed = await ElMessageBox.confirm(
      t('ui.kernel.print_design.delete_confirm', { name: draft.value.name }),
      {
        type: 'warning',
        confirmButtonText: t('common.action.delete'),
        cancelButtonText: t('common.action.cancel'),
      },
    ).then(
      () => true,
      () => false,
    )
    if (!confirmed) {
      return
    }
    const navigation = sequence
    const code = objectCode.value
    try {
      await api.kernel.deletePrintTemplate(id)
      ElMessage.success(t('common.message.deleted'))
    } catch (error) {
      // 删除失败：草稿原样保留，不重新加载
      notifyError(error, t)
      return
    }
    // 删除期间用户若已切换 / 新增，只刷新列表，不替换他当前的草稿
    if (navigation === sequence) {
      await loadObject()
    } else if (code !== null) {
      await refreshTemplates(code)
    }
  }

  /** 预览当前（未保存的）版面：不带记录 ID，用示例数据 */
  async function preview(): Promise<void> {
    const code = objectCode.value
    if (code === null) {
      return
    }
    errorList.value = []
    previewing.value = true
    try {
      const file = await api.kernel.previewPrintLayout(code, { layout: draft.value.layout })
      closePreview()
      previewUrl.value = URL.createObjectURL(file.data)
      previewPages.value = await countPdfPages(file.data)
    } catch (error) {
      if (isProblemDetails(error) && error.errors && error.errors.length > 0) {
        errorList.value = error.errors as FieldError[]
      }
      notifyError(error, t)
    } finally {
      previewing.value = false
    }
  }

  function closePreview(): void {
    if (previewUrl.value) {
      URL.revokeObjectURL(previewUrl.value)
      previewUrl.value = null
    }
  }

  onBeforeUnmount(closePreview)

  return {
    objects,
    objectCode,
    fields,
    templates,
    selectedId,
    dirty,
    draft,
    loading,
    failed,
    saving,
    previewing,
    previewUrl,
    previewPages,
    layoutErrors,
    nameError,
    objectLabel,
    load,
    loadObject,
    open,
    select,
    newTemplate,
    save,
    remove,
    preview,
    closePreview,
  }
}

function fieldError(field: string, key: string, args?: Record<string, JsonValue>): FieldError {
  return { field, code: key, messageKey: key, ...(args ? { args } : {}) }
}
