<script setup lang="ts">
import {
  isProblemDetails,
  type DepartmentDto,
  type SaveUserRequest,
  type UserDto,
} from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

import { buildDepartmentTree, type DepartmentNode } from '../pages/department-tree'

const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'
const MAX_ACCOUNT = 50
const MAX_NAME = 100
/** 与登录一致：11 位、以 1 开头（ADR 0026 #8） */
const PHONE_PATTERN = /^1\d{10}$/

/**
 * 用户新增 / 修改（F-B09，BE-102）：账号与手机号创建后不可改（换绑走 UserPhoneChangeDialog，BE-103）；
 * 所属部门多选，新选的须启用；启用用户数达上限时新增启用用户会被后端拒绝（BE-104），提示即后端给的文案。
 */
const props = defineProps<{
  /** 全部部门（用于选所属部门） */
  departments: readonly DepartmentDto[]
  /** 修改的用户；`null` 为新增 */
  user: UserDto | null
}>()
const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{ saved: [] }>()

const { t } = useI18n()
const api = useApi()

interface Draft {
  account: string
  name: string
  phone: string
  departmentIds: string[]
  isEnabled: boolean
  version: number | null
}

const emptyDraft = (): Draft => ({
  account: '',
  name: '',
  phone: '',
  departmentIds: [],
  isEnabled: true,
  version: null,
})

const draft = ref<Draft>(emptyDraft())
const errorList = ref<FieldError[]>([])
const saving = ref(false)
const editingId = ref<string | null>(null)
/** 打开时已选的部门：它们后来被停用仍可保留 */
const originalDepartmentIds = ref<readonly string[]>([])

const creating = computed(() => editingId.value === null)
const title = computed(() =>
  t(creating.value ? 'ui.basedata.user.dialog.create' : 'ui.basedata.user.dialog.edit'),
)
const errors = computed(() => {
  const map = new Map<string, string>()
  for (const item of errorList.value) {
    if (!map.has(item.field)) {
      map.set(item.field, t(item.messageKey, (item.args ?? {}) as Record<string, JsonValue>))
    }
  }
  return map
})
const departmentTree = computed(() => buildDepartmentTree(props.departments))

function disableDepartment(node: DepartmentNode): boolean {
  return !node.isEnabled && !originalDepartmentIds.value.includes(node.id)
}

function fieldError(field: string, key: string, args?: Record<string, JsonValue>): FieldError {
  return { field, code: key, messageKey: key, ...(args ? { args } : {}) }
}

function validate(): FieldError[] {
  const list: FieldError[] = []
  const d = draft.value
  if (creating.value) {
    const account = d.account.trim()
    if (account === '') {
      list.push(fieldError('account', 'validation.required'))
    } else if ([...account].length > MAX_ACCOUNT) {
      list.push(fieldError('account', 'validation.max_length', { max: MAX_ACCOUNT }))
    }
    const phone = d.phone.trim()
    if (phone === '') {
      list.push(fieldError('phone', 'validation.required'))
    } else if (!PHONE_PATTERN.test(phone)) {
      list.push(fieldError('phone', 'validation.pattern'))
    }
  }
  const name = d.name.trim()
  if (name === '') {
    list.push(fieldError('name', 'validation.required'))
  } else if ([...name].length > MAX_NAME) {
    list.push(fieldError('name', 'validation.max_length', { max: MAX_NAME }))
  }
  return list
}

function toRequest(): SaveUserRequest {
  const d = draft.value
  return {
    // 账号与手机号不可改：修改时带原值，后端只拒绝「与原值不同」
    account: d.account.trim(),
    phone: d.phone.trim(),
    name: d.name.trim(),
    departmentIds: d.departmentIds,
    isEnabled: d.isEnabled,
    version: d.version,
  }
}

function reset(user: UserDto | null): void {
  editingId.value = user?.id ?? null
  originalDepartmentIds.value = user?.departmentIds ?? []
  errorList.value = []
  draft.value = user
    ? {
        account: user.account,
        name: user.name,
        phone: user.phone,
        departmentIds: [...user.departmentIds],
        isEnabled: user.isEnabled,
        version: user.version,
      }
    : emptyDraft()
}

async function save(): Promise<void> {
  errorList.value = validate()
  if (errorList.value.length > 0) {
    return
  }
  saving.value = true
  try {
    if (editingId.value === null) {
      await api.basedata.createUser(toRequest())
    } else {
      await api.basedata.updateUser(editingId.value, toRequest())
    }
    ElMessage.success(t('common.message.saved'))
    open.value = false
    emit('saved')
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
  if (isProblemDetails(error) && error.code === CONCURRENCY_CONFLICT && editingId.value) {
    const reload = await ElMessageBox.confirm(errorText(error, t), {
      type: 'warning',
      confirmButtonText: t('common.action.reload'),
      cancelButtonText: t('common.action.cancel'),
    }).then(
      () => true,
      () => false,
    )
    if (reload) {
      try {
        reset(await api.basedata.getUser(editingId.value))
      } catch (reloadError) {
        notifyError(reloadError, t)
      }
    }
    return
  }
  notifyError(error, t)
}

watch(open, (value) => {
  if (value) {
    reset(props.user)
  }
})
</script>

<template>
  <el-dialog v-model="open" :title="title" width="520px" destroy-on-close>
    <el-form :model="draft" label-width="100px" @submit.prevent>
      <el-form-item
        :label="t('ui.basedata.user.form.account')"
        :error="errors.get('account')"
        :required="creating"
      >
        <el-input v-model="draft.account" :disabled="!creating" :maxlength="MAX_ACCOUNT" />
      </el-form-item>
      <el-form-item :label="t('ui.basedata.user.form.name')" :error="errors.get('name')" required>
        <el-input v-model="draft.name" :maxlength="MAX_NAME" />
      </el-form-item>
      <el-form-item
        :label="t('ui.basedata.user.form.phone')"
        :error="errors.get('phone')"
        :required="creating"
      >
        <el-input v-model="draft.phone" :disabled="!creating" maxlength="11" />
        <div v-if="!creating" class="user-form__hint">
          {{ t('ui.basedata.user.form.phone_fixed') }}
        </div>
      </el-form-item>
      <el-form-item
        :label="t('ui.basedata.user.form.departments')"
        :error="errors.get('departmentIds')"
      >
        <el-tree-select
          v-model="draft.departmentIds"
          :data="departmentTree"
          node-key="id"
          :props="{
            label: 'name',
            children: 'children',
            disabled: (data: unknown) => disableDepartment(data as DepartmentNode),
          }"
          multiple
          check-strictly
          clearable
          filterable
          default-expand-all
          :placeholder="t('common.placeholder.select')"
        />
      </el-form-item>
      <el-form-item :label="t('ui.basedata.user.form.enabled')">
        <el-switch v-model="draft.isEnabled" :disabled="user?.isTenantAdmin" />
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="open = false">{{ t('common.action.cancel') }}</el-button>
      <el-button type="primary" :loading="saving" @click="save">
        {{ t('common.action.save') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.user-form__hint {
  width: 100%;
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}
</style>
