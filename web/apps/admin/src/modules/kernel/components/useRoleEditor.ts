import {
  isProblemDetails,
  type PermissionCatalogDto,
  type RoleDto,
  type RoleSummaryDto,
} from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

import { fieldRulesFromMap, fieldRulesToMap, scopesFromMap, scopesToMap } from './permission-model'

const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'
const MAX_NAME = 50

interface Draft {
  name: string
  description: string
  defaultScope: string
  permissions: string[]
  scopeOverrides: Record<string, string>
  fieldRules: Record<string, string>
  userIds: string[]
  version: number | null
}

function blankDraft(): Draft {
  return {
    name: '',
    description: '',
    defaultScope: 'self',
    permissions: [],
    scopeOverrides: {},
    fieldRules: {},
    userIds: [],
    version: null,
  }
}

/** 角色与权限页的状态与动作（FE-104）：加载、选择、新增 / 保存 / 复制 / 删除、成员分配 */
export function useRoleEditor() {
  const { t, te } = useI18n()
  const api = useApi()

  const roles = shallowRef<RoleSummaryDto[]>([])
  const catalog = shallowRef<PermissionCatalogDto>({ items: [], objectCodes: [] })
  /** 选中的角色；`null` 表示正在新建 */
  const selectedId = ref<string | null>(null)
  const creating = ref(false)
  const preset = ref(false)
  const draft = ref<Draft>(blankDraft())
  const errorList = ref<FieldError[]>([])
  const tab = ref('basic')
  const loading = ref(false)
  const failed = ref(false)
  const saving = ref(false)
  const savingMembers = ref(false)

  const errors = computed(() => {
    const map = new Map<string, string>()
    for (const item of errorList.value) {
      if (!map.has(item.field)) {
        map.set(item.field, t(item.messageKey, (item.args ?? {}) as Record<string, JsonValue>))
      }
    }
    return map
  })

  const roleName = (r: { name: string; nameKey?: string | null }): string =>
    r.nameKey && te(r.nameKey) ? t(r.nameKey) : r.name

  function apply(role: RoleDto): void {
    selectedId.value = role.id
    creating.value = false
    preset.value = role.isPreset
    errorList.value = []
    draft.value = {
      name: roleName(role),
      description: role.description ?? '',
      defaultScope: role.defaultScope,
      permissions: [...role.permissions],
      scopeOverrides: scopesToMap(role.dataScopes),
      fieldRules: fieldRulesToMap(role.fieldRules),
      userIds: [...role.userIds],
      version: role.version,
    }
  }

  async function select(id: string): Promise<void> {
    try {
      apply(await api.kernel.getRole(id))
    } catch (error) {
      notifyError(error, t)
    }
  }

  function startCreate(): void {
    selectedId.value = null
    creating.value = true
    preset.value = false
    errorList.value = []
    draft.value = blankDraft()
    tab.value = 'basic'
  }

  async function load(keep: string | null = selectedId.value): Promise<void> {
    loading.value = true
    failed.value = false
    try {
      const [list, items] = await Promise.all([
        api.kernel.listRoles(),
        api.kernel.getPermissionCatalog(),
      ])
      roles.value = list
      catalog.value = items
      const target = list.find((r) => r.id === keep) ?? list[0]
      if (target) {
        await select(target.id)
      }
    } catch (error) {
      failed.value = true
      notifyError(error, t)
    } finally {
      loading.value = false
    }
  }

  function validate(): FieldError[] {
    const name = draft.value.name.trim()
    if (name === '') {
      return [{ field: 'name', code: 'validation.required', messageKey: 'validation.required' }]
    }
    return [...name].length > MAX_NAME
      ? [
          {
            field: 'name',
            code: 'validation.max_length',
            messageKey: 'validation.max_length',
            args: { max: MAX_NAME },
          },
        ]
      : []
  }

  async function save(): Promise<void> {
    errorList.value = validate()
    if (errorList.value.length > 0) {
      tab.value = 'basic'
      return
    }
    const d = draft.value
    const body = {
      name: d.name.trim(),
      description: d.description.trim() || null,
      defaultScope: d.defaultScope,
      permissions: d.permissions,
      dataScopes: scopesFromMap(d.scopeOverrides),
      fieldRules: fieldRulesFromMap(d.fieldRules),
      version: d.version,
    }
    saving.value = true
    try {
      const saved = creating.value
        ? await api.kernel.createRole(body)
        : await api.kernel.updateRole(selectedId.value as string, body)
      ElMessage.success(t('common.message.saved'))
      roles.value = await api.kernel.listRoles()
      apply(saved)
    } catch (error) {
      await onFailed(error)
    } finally {
      saving.value = false
    }
  }

  async function saveMembers(): Promise<void> {
    if (selectedId.value === null) {
      return
    }
    savingMembers.value = true
    try {
      const saved = await api.kernel.setRoleUsers(selectedId.value, {
        userIds: draft.value.userIds,
        version: draft.value.version,
      })
      ElMessage.success(t('common.message.saved'))
      // 只更新版本与成员，不覆盖尚未保存的其他编辑
      draft.value = { ...draft.value, userIds: [...saved.userIds], version: saved.version }
      roles.value = await api.kernel.listRoles()
    } catch (error) {
      await onFailed(error)
    } finally {
      savingMembers.value = false
    }
  }

  async function onFailed(error: unknown): Promise<void> {
    if (isProblemDetails(error) && error.errors && error.errors.length > 0) {
      errorList.value = error.errors as FieldError[]
    }
    if (isProblemDetails(error) && error.code === CONCURRENCY_CONFLICT) {
      const reload = await ElMessageBox.confirm(errorText(error, t), {
        type: 'warning',
        confirmButtonText: t('common.action.reload'),
        cancelButtonText: t('common.action.cancel'),
      }).then(
        () => true,
        () => false,
      )
      if (reload) {
        await load(selectedId.value)
      }
      return
    }
    notifyError(error, t)
  }

  async function copy(): Promise<void> {
    const id = selectedId.value
    if (id === null) {
      return
    }
    const name = await ElMessageBox.prompt(
      t('ui.kernel.role.copy_prompt'),
      t('ui.kernel.role.copy'),
      {
        inputValue: t('ui.kernel.role.copy_name', { name: draft.value.name }),
        confirmButtonText: t('common.action.save'),
        cancelButtonText: t('common.action.cancel'),
      },
    ).then(
      (r) => r.value.trim(),
      () => null,
    )
    if (!name) {
      return
    }
    try {
      const created = await api.kernel.copyRole(id, { name })
      ElMessage.success(t('common.message.saved'))
      roles.value = await api.kernel.listRoles()
      apply(created)
    } catch (error) {
      notifyError(error, t)
    }
  }

  async function remove(): Promise<void> {
    const id = selectedId.value
    if (id === null) {
      return
    }
    const confirmed = await ElMessageBox.confirm(
      t('ui.kernel.role.delete_confirm', { name: draft.value.name }),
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
      await api.kernel.deleteRole(id)
      ElMessage.success(t('common.message.deleted'))
      selectedId.value = null
      await load(null)
    } catch (error) {
      notifyError(error, t)
    }
  }
  void load()

  return {
    roles,
    catalog,
    selectedId,
    creating,
    preset,
    draft,
    tab,
    loading,
    failed,
    saving,
    savingMembers,
    errors,
    roleName,
    load,
    select,
    startCreate,
    save,
    saveMembers,
    copy,
    remove,
  }
}
