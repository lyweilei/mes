<script setup lang="ts">
import {
  isProblemDetails,
  type DepartmentDto,
  type SaveDepartmentRequest,
  type UserDto,
} from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

import {
  buildDepartmentTree,
  selfAndDescendantIds,
  type DepartmentNode,
} from '../pages/department-tree'

const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'
const MAX_CODE = 50
const MAX_NAME = 100

/**
 * 部门新增 / 修改（F-B07，BE-101）：编码创建后不可改；上级不能选自己与下级（后端同样拒绝）；
 * 新选的上级 / 负责人必须启用（已选的后来被停用仍可保留）。后端字段级错误回填到对应输入框。
 */
const props = defineProps<{
  /** 全部部门（用于选上级） */
  departments: readonly DepartmentDto[]
  /** 修改的部门；`null` 为新增 */
  department: DepartmentDto | null
  /** 新增时预选的上级 */
  defaultParentId?: string | null
  /** 已知的负责人信息（用于回显名称） */
  leaders: ReadonlyMap<string, UserDto>
}>()
const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{ saved: [] }>()

const { t } = useI18n()
const api = useApi()

interface Draft {
  code: string
  name: string
  parentId: string | null
  leaderUserId: string | null
  isEnabled: boolean
  version: number | null
}

const emptyDraft = (parentId: string | null = null): Draft => ({
  code: '',
  name: '',
  parentId,
  leaderUserId: null,
  isEnabled: true,
  version: null,
})

const draft = ref<Draft>(emptyDraft())
const errorList = ref<FieldError[]>([])
const saving = ref(false)
const editingId = ref<string | null>(null)
const leaderOptions = ref<UserDto[]>([])
const leaderLoading = ref(false)
/** 保存时打开时的上级 / 负责人：它们后来被停用仍可保留，不当作「新选」 */
const originalParentId = ref<string | null>(null)

const creating = computed(() => editingId.value === null)
const title = computed(() =>
  t(creating.value ? 'ui.basedata.department.dialog.create' : 'ui.basedata.department.dialog.edit'),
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

/** 上级候选：排除自己与全部下级；新选的须启用（当前上级即使已停用也保留可选） */
const parentTree = computed<DepartmentNode[]>(() => {
  const excluded = editingId.value
    ? selfAndDescendantIds(props.departments, editingId.value)
    : new Set<string>()
  const usable = props.departments.filter((d) => !excluded.has(d.id))
  return buildDepartmentTree(usable)
})

function disableParent(node: DepartmentNode): boolean {
  return !node.isEnabled && node.id !== originalParentId.value
}

function fieldError(field: string, key: string, args?: Record<string, JsonValue>): FieldError {
  return { field, code: key, messageKey: key, ...(args ? { args } : {}) }
}

function validate(): FieldError[] {
  const list: FieldError[] = []
  const code = draft.value.code.trim()
  const name = draft.value.name.trim()
  if (creating.value) {
    if (code === '') {
      list.push(fieldError('code', 'validation.required'))
    } else if ([...code].length > MAX_CODE) {
      list.push(fieldError('code', 'validation.max_length', { max: MAX_CODE }))
    }
  }
  if (name === '') {
    list.push(fieldError('name', 'validation.required'))
  } else if ([...name].length > MAX_NAME) {
    list.push(fieldError('name', 'validation.max_length', { max: MAX_NAME }))
  }
  return list
}

function toRequest(): SaveDepartmentRequest {
  const d = draft.value
  return {
    ...(creating.value ? { code: d.code.trim() } : {}),
    name: d.name.trim(),
    parentId: d.parentId,
    leaderUserId: d.leaderUserId,
    isEnabled: d.isEnabled,
    version: d.version,
  }
}

async function searchLeaders(keyword: string): Promise<void> {
  leaderLoading.value = true
  try {
    const result = await api.basedata.listUsers(keyword.trim() || undefined, undefined, true, 1, 20)
    leaderOptions.value = result.items
  } catch (error) {
    notifyError(error, t)
  } finally {
    leaderLoading.value = false
  }
}

/** 选项里要包含当前负责人，否则下拉只显示 ID */
const leaderChoices = computed(() => {
  const current = draft.value.leaderUserId
  const known = current ? props.leaders.get(current) : undefined
  return known && !leaderOptions.value.some((u) => u.id === known.id)
    ? [known, ...leaderOptions.value]
    : leaderOptions.value
})

function reset(department: DepartmentDto | null): void {
  editingId.value = department?.id ?? null
  originalParentId.value = department?.parentId ?? null
  errorList.value = []
  draft.value = department
    ? {
        code: department.code,
        name: department.name,
        parentId: department.parentId ?? null,
        leaderUserId: department.leaderUserId ?? null,
        isEnabled: department.isEnabled,
        version: department.version,
      }
    : emptyDraft(props.defaultParentId ?? null)
  void searchLeaders('')
}

async function save(): Promise<void> {
  errorList.value = validate()
  if (errorList.value.length > 0) {
    return
  }
  saving.value = true
  try {
    if (editingId.value === null) {
      await api.basedata.createDepartment(toRequest())
    } else {
      await api.basedata.updateDepartment(editingId.value, toRequest())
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
        reset(await api.basedata.getDepartment(editingId.value))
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
    reset(props.department)
  }
})
</script>

<template>
  <el-dialog v-model="open" :title="title" width="520px" destroy-on-close>
    <el-form :model="draft" label-width="100px" @submit.prevent>
      <el-form-item
        :label="t('ui.basedata.department.form.code')"
        :error="errors.get('code')"
        :required="creating"
      >
        <el-input v-model="draft.code" :disabled="!creating" :maxlength="MAX_CODE" />
      </el-form-item>
      <el-form-item
        :label="t('ui.basedata.department.form.name')"
        :error="errors.get('name')"
        required
      >
        <el-input v-model="draft.name" :maxlength="MAX_NAME" />
      </el-form-item>
      <el-form-item
        :label="t('ui.basedata.department.form.parent')"
        :error="errors.get('parentId')"
      >
        <el-tree-select
          v-model="draft.parentId"
          :data="parentTree"
          node-key="id"
          :props="{
            label: 'name',
            children: 'children',
            disabled: (data: unknown) => disableParent(data as DepartmentNode),
          }"
          check-strictly
          clearable
          filterable
          default-expand-all
          :placeholder="t('ui.basedata.department.form.parent_placeholder')"
        />
      </el-form-item>
      <el-form-item
        :label="t('ui.basedata.department.form.leader')"
        :error="errors.get('leaderUserId')"
      >
        <el-select
          v-model="draft.leaderUserId"
          filterable
          remote
          clearable
          :remote-method="searchLeaders"
          :loading="leaderLoading"
          :placeholder="t('common.placeholder.select')"
        >
          <el-option
            v-for="user in leaderChoices"
            :key="user.id"
            :value="user.id"
            :label="user.name"
          />
        </el-select>
      </el-form-item>
      <el-form-item :label="t('ui.basedata.department.form.enabled')">
        <el-switch v-model="draft.isEnabled" />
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
