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
  declaredFromSchema,
  mergeDetails,
  validateDetails,
  type DetailDeclared,
} from './detail-draft'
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
  /** 业务模块声明的明细子表（来自编辑模式的表单 Schema）；没有子表的对象为空 */
  const declared = shallowRef<DetailDeclared[]>([])
  /** 子表键 → 行对象的字段清单（列名、是否必填、默认值控件） */
  const detailFields = shallowRef<ReadonlyMap<string, FieldDefinitionDto[]>>(new Map())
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
    draft.value.details = mergeDetails(dto.details, declared.value)
    errorList.value = []
  }

  function startCreate(): void {
    selectedId.value = null
    draft.value = emptyFormDraft(
      fields.value.map((field) => field.key),
      t('ui.kernel.form_design.group_default_title', { n: 1 }),
    )
    draft.value.details = mergeDetails([], declared.value)
    errorList.value = []
  }

  /**
   * 取对象声明的子表与行对象字段。取不到表单 Schema 时不阻断设计页：
   * 退回到已保存设计里的子表与列键，保存时原样带回，不会丢掉已有的子表设计。
   */
  async function loadDeclared(
    code: string,
    formList: readonly FormDefinitionDto[],
  ): Promise<{ declared: DetailDeclared[]; fields: Map<string, FieldDefinitionDto[]> }> {
    let list: DetailDeclared[]
    try {
      list = declaredFromSchema((await api.kernel.getFormSchema(code, 'edit')).details)
    } catch {
      const saved = new Map<string, DetailDeclared>()
      for (const form of formList) {
        for (const detail of form.details) {
          const item = saved.get(detail.key) ?? {
            key: detail.key,
            objectCode: '',
            titleKey: null,
            title: null,
            columnKeys: [],
            pickerColumn: null,
          }
          for (const column of detail.columns) {
            if (!item.columnKeys.includes(column.key)) {
              item.columnKeys.push(column.key)
            }
          }
          saved.set(detail.key, item)
        }
      }
      list = [...saved.values()]
    }
    const fields = new Map<string, FieldDefinitionDto[]>()
    await Promise.all(
      list
        .filter((detail) => detail.objectCode !== '')
        .map(async (detail) => {
          try {
            fields.set(detail.key, await api.kernel.listFields(detail.objectCode))
          } catch {
            // 行对象字段取不到：列名退回键、默认值不可设，不阻断
          }
        }),
    )
    return { declared: list, fields }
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
      const subtables = await loadDeclared(code, formList)
      if (current !== sequence) {
        return
      }
      declared.value = subtables.declared
      detailFields.value = subtables.fields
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
    errorList.value = [
      ...validateFormDraft(draft.value, fields.value),
      ...validateDetails(draft.value.details, detailFields.value),
    ]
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
    declared,
    detailFields,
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
