<script setup lang="ts">
// 审批流配置（FE-205，F-K13）：选业务对象 → 开关 → 编排节点 → 保存。
// 修改只影响之后提交的审批；已保存过的流程保存时带回 version（乐观并发）。
import {
  isProblemDetails,
  type ApprovalFlowDto,
  type ApprovalNodeDto,
  type DepartmentDto,
  type RoleSummaryDto,
  type UserDto,
} from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

import ApprovalNodesEditor from '../components/ApprovalNodesEditor.vue'
import { toSaveRequest, validateNodes } from '../components/approval-draft'

const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'
const PAGE_SIZE = 200
/** 最多读取的用户页数（共 1000 人）；超出的审批人仍保留，只是不在候选里 */
const MAX_PAGES = 5

const { t, te } = useI18n()
const api = useApi()

const flows = shallowRef<ApprovalFlowDto[]>([])
const users = shallowRef<UserDto[]>([])
const roles = shallowRef<RoleSummaryDto[]>([])
const departments = shallowRef<DepartmentDto[]>([])
const selectedCode = ref<string | null>(null)
const isEnabled = ref(false)
const nodes = ref<ApprovalNodeDto[]>([])
const version = ref<number | null>(null)
const errorList = ref<FieldError[]>([])
const loading = ref(false)
const failed = ref(false)
const saving = ref(false)

const selected = computed(() => flows.value.find((f) => f.objectCode === selectedCode.value))
const errors = computed(() => {
  const map = new Map<string, string>()
  for (const item of errorList.value) {
    if (!map.has(item.field)) {
      map.set(item.field, t(item.messageKey, (item.args ?? {}) as Record<string, JsonValue>))
    }
  }
  return map
})

const flowName = (f: ApprovalFlowDto): string => (te(f.nameKey) ? t(f.nameKey) : f.objectCode)

function select(f: ApprovalFlowDto): void {
  selectedCode.value = f.objectCode
  isEnabled.value = f.isEnabled
  nodes.value = f.nodes.map((n) => ({ ...n, userIds: n.userIds ? [...n.userIds] : n.userIds }))
  version.value = f.version ?? null
  errorList.value = []
}

async function loadUsers(): Promise<UserDto[]> {
  const all: UserDto[] = []
  for (let page = 1; page <= MAX_PAGES; page++) {
    const result = await api.basedata.listUsers(undefined, undefined, undefined, page, PAGE_SIZE)
    all.push(...result.items)
    if (all.length >= result.total) {
      break
    }
  }
  return all
}

async function load(keep: string | null = selectedCode.value): Promise<void> {
  loading.value = true
  failed.value = false
  try {
    // 候选列表各自需要用户 / 角色 / 部门的查看权限；缺权限时只是没有候选，不影响查看流程
    const [list, userList, roleList, departmentList] = await Promise.all([
      api.kernel.listApprovalFlows(),
      loadUsers().catch(() => [] as UserDto[]),
      api.kernel.listRoles().catch(() => [] as RoleSummaryDto[]),
      api.basedata.listDepartments().catch(() => ({ items: [] as DepartmentDto[] })),
    ])
    flows.value = list
    users.value = userList
    roles.value = roleList
    departments.value = departmentList.items
    const target = list.find((f) => f.objectCode === keep) ?? list[0]
    if (target) {
      select(target)
    }
  } catch (error) {
    failed.value = true
    notifyError(error, t)
  } finally {
    loading.value = false
  }
}

function applyFieldErrors(error: unknown): void {
  if (isProblemDetails(error) && error.errors && error.errors.length > 0) {
    errorList.value = error.errors as FieldError[]
  }
}

async function save(): Promise<void> {
  const code = selectedCode.value
  if (!code) {
    return
  }
  errorList.value = validateNodes(isEnabled.value, nodes.value)
  if (errorList.value.length > 0) {
    return
  }
  saving.value = true
  try {
    const saved = await api.kernel.saveApprovalFlow(
      code,
      toSaveRequest(isEnabled.value, nodes.value, version.value),
    )
    ElMessage.success(t('common.message.saved'))
    flows.value = flows.value.map((f) => (f.objectCode === code ? saved : f))
    // 等待期间若已切到别的对象，不覆盖当前草稿
    if (selectedCode.value === code) {
      select(saved)
    }
  } catch (error) {
    await onSaveFailed(error, code)
  } finally {
    saving.value = false
  }
}

async function onSaveFailed(error: unknown, code: string): Promise<void> {
  applyFieldErrors(error)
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
      await load(code)
    }
    return
  }
  notifyError(error, t)
}

void load()
</script>

<template>
  <el-card :header="t('ui.kernel.approval.title')">
    <el-result v-if="failed" icon="error" :title="t('ui.kernel.approval.load_failed')">
      <template #extra>
        <el-button type="primary" @click="load()">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <el-empty
      v-else-if="!loading && flows.length === 0"
      :description="t('ui.kernel.approval.empty')"
    />
    <div v-else v-loading="loading" class="approval-page">
      <el-menu class="approval-page__objects" :default-active="selectedCode ?? ''">
        <el-menu-item
          v-for="f in flows"
          :key="f.objectCode"
          :index="f.objectCode"
          @click="select(f)"
        >
          <span>{{ flowName(f) }}</span>
          <el-tag v-if="!f.isConfigured" size="small" type="info" class="approval-page__tag">
            {{ t('ui.kernel.approval.not_configured') }}
          </el-tag>
          <el-tag v-else-if="f.isEnabled" size="small" type="success" class="approval-page__tag">
            {{ t('ui.kernel.approval.enabled_on') }}
          </el-tag>
        </el-menu-item>
      </el-menu>
      <el-form v-if="selected" class="approval-page__editor" label-position="top" @submit.prevent>
        <el-form-item :label="t('ui.kernel.approval.enabled')">
          <el-switch v-model="isEnabled" />
          <span class="approval-page__hint">{{ t('ui.kernel.approval.enabled_hint') }}</span>
        </el-form-item>
        <el-form-item :label="t('ui.kernel.approval.nodes')" :error="errors.get('nodes')">
          <ApprovalNodesEditor
            v-model="nodes"
            :users="users"
            :roles="roles"
            :departments="departments"
            :errors="errors"
          />
          <div class="approval-page__hint">{{ t('ui.kernel.approval.nodes_hint') }}</div>
        </el-form-item>
        <el-form-item>
          <el-button
            v-permission="'kernel.approval.manage'"
            type="primary"
            :loading="saving"
            @click="save"
          >
            {{ t('common.action.save') }}
          </el-button>
        </el-form-item>
      </el-form>
    </div>
  </el-card>
</template>

<style scoped>
.approval-page {
  display: flex;
  gap: var(--el-spacing-lg, 24px);
  min-height: 240px;
}

.approval-page__objects {
  flex: none;
  width: 220px;
}

.approval-page__editor {
  flex: 1;
  min-width: 0;
}

.approval-page__tag {
  margin-left: var(--el-spacing-sm, 8px);
}

.approval-page__hint {
  margin-left: var(--el-spacing-md, 12px);
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}
</style>
