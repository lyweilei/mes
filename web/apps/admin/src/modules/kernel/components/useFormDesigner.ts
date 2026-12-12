import {
  isProblemDetails,
  type BusinessObjectDto,
  type FieldDefinitionDto,
  type FormDefinitionDto,
  type RoleSummaryDto,
} from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

import {
  clampSpans,
  draftFromDefinition,
  emptyFormDraft,
  toRequest,
  validateFormDraft,
  type FormDraft,
} from './form-draft'

const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'

/**
 * 表单设计页的状态与动作（FE-108）：选业务对象 → 该对象的字段、表单设计、角色；选择 / 新增 / 保存 / 删除。
 * 保存带 `version`，409 时提示并可重新加载；后端字段错误按路径回填（与前端校验同路径）。
 */
export function useFormDesigner() {
  const { t, te } = useI18n()
  const api = useApi()

  const objects = shallowRef<BusinessObjectDto[]>([])
  const objectCode = ref<string | null>(null)
  const fields = shallowRef<FieldDefinitionDto[]>([])
  const forms = shallowRef<FormDefinitionDto[]>([])
  const roles = shallowRef<RoleSummaryDto[]>([])
  /** 选中的表单；`null` 表示正在新建 */
  const selectedId = ref<string | null>(null)
  const draft = ref<FormDraft>(emptyFormDraft([], ''))
  const errorList = ref<FieldError[]>([])
  const loading = ref(false)
  const failed = ref(false)
  const saving = ref(false)

  /** 只采用最后一次加载的结果（快速切换对象时旧响应可能后到） */
  let sequence = 0

  const errors = computed(() => {
    const map = new Map<string, string>()
    for (const item of errorList.value) {
      if (!map.has(item.field)) {
        map.set(item.field, t(item.messageKey, (item.args ?? {}) as Record<string, JsonValue>))
      }
    }
    return map
  })

  const objectLabel = (code: string): string => (te(`object.${code}`) ? t(`object.${code}`) : code)
  const roleName = (role: { name: string; nameKey?: string | null }): string =>
    role.nameKey && te(role.nameKey) ? t(role.nameKey) : role.name

  function apply(dto: FormDefinitionDto): void {
    selectedId.value = dto.id
    draft.value = draftFromDefinition(dto)
    errorList.value = []
  }

  function startCreate(): void {
    selectedId.value = null
    draft.value = emptyFormDraft(
      fields.value.map((field) => field.key),
      t('ui.kernel.form_design.group_default_title', { n: 1 }),
    )
    errorList.value = []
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
      const [fieldList, formList] = await Promise.all([
        api.kernel.listFields(code),
        api.kernel.listFormDefinitions(code),
      ])
      if (current !== sequence) {
        return
      }
      fields.value = fieldList
      forms.value = formList
      const target = formList.find((form) => form.id === keep) ?? formList[0]
      if (target) {
        apply(target)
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
      if (objects.value.length === 0) {
        const [objectList, roleList] = await Promise.all([
          api.kernel.listBusinessObjects(),
          api.kernel.listRoles(),
        ])
        objects.value = objectList
        roles.value = roleList
        objectCode.value = objectList[0]?.code ?? null
      }
    } catch (error) {
      failed.value = true
      notifyError(error, t)
      return
    }
    await loadObject()
  }

  function select(id: string): void {
    const form = forms.value.find((item) => item.id === id)
    if (form) {
      apply(form)
    }
  }

  /** 列数改小后，已设的跨列数收敛 */
  function onColumnsChanged(): void {
    clampSpans(draft.value)
  }

  async function save(): Promise<void> {
    const code = objectCode.value
    if (code === null) {
      return
    }
    errorList.value = validateFormDraft(draft.value, fields.value)
    if (errorList.value.length > 0) {
      return
    }
    saving.value = true
    try {
      const request = toRequest(draft.value)
      const id = selectedId.value
      const saved: FormDefinitionDto =
        id === null
          ? await api.kernel.createFormDefinition(code, request)
          : await api.kernel.updateFormDefinition(code, id, request)
      ElMessage.success(t('common.message.saved'))
      await loadObject(saved.id)
    } catch (error) {
      await onSaveFailed(error)
    } finally {
      saving.value = false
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
    const code = objectCode.value
    const id = selectedId.value
    if (code === null || id === null) {
      return
    }
    const confirmed = await ElMessageBox.confirm(
      t('ui.kernel.form_design.delete_confirm', { name: draft.value.name }),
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
    try {
      await api.kernel.deleteFormDefinition(code, id)
      ElMessage.success(t('common.message.deleted'))
    } catch (error) {
      notifyError(error, t)
    }
    await loadObject()
  }

  return {
    objects,
    objectCode,
    fields,
    forms,
    roles,
    selectedId,
    draft,
    loading,
    failed,
    saving,
    errors,
    objectLabel,
    roleName,
    load,
    loadObject,
    select,
    startCreate,
    onColumnsChanged,
    save,
    remove,
  }
}
