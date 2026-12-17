<script setup lang="ts">
// 审批办理（FE-206，F-K13）：我的待办 / 已办 / 发起；同意、驳回、转交（待办），撤回（发起）；点行查看审批进度。
// 列表接口按游标分页（没有总数），「加载更多」追加；是否有权办理由后端按「待办是否属于当前用户」决定。
import type { ApprovalInstanceSummaryDto, ApprovalTaskDto, LookupItem } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, onMounted, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { useUserNames } from '@/platform/audit/useUserNames'
import { useShellStore } from '@/platform/layout/shell.store'

import ApprovalActionDialog, {
  type ApprovalActionKind,
} from '../components/ApprovalActionDialog.vue'
import ApprovalProgressDrawer from '../components/ApprovalProgressDrawer.vue'
import {
  formatTime,
  instanceStatusKey,
  instanceTagType,
  objectNameKey,
  taskStatusKey,
  taskTagType,
  type ApprovalTab,
} from '../components/approval-format'
import { useCursorList } from '../components/useCursorList'

const { t, te } = useI18n()
const api = useApi()
const shell = useShellStore()
const { names, resolve } = useUserNames()

const tab = ref<ApprovalTab>('todo')
const progressId = ref<string | null>(null)
const dialogAction = ref<ApprovalActionKind | null>(null)
const dialogTask = shallowRef<ApprovalTaskDto | null>(null)
const submitting = ref(false)
const users = shallowRef<LookupItem[]>([])

const todo = useCursorList((cursor) => api.kernel.listApprovalTodo(undefined, cursor))
const done = useCursorList((cursor) => api.kernel.listApprovalDone(undefined, cursor))
const started = useCursorList((cursor) => api.kernel.listApprovalStarted(undefined, cursor))
const lists = { todo, done, started }
const current = computed(() => lists[tab.value])
const currentUserId = computed(() => shell.user?.userId ?? null)

/** el-table 的行类型是宽泛的 DefaultRow，两张表各自按接口项收窄 */
const asTask = (row: unknown): ApprovalTaskDto => row as ApprovalTaskDto
const asInstance = (row: unknown): ApprovalInstanceSummaryDto => row as ApprovalInstanceSummaryDto

/** 与后端 WithdrawAsync 一致：审批中或挂起、仍在首节点、且没有人处理过（列表只含本人发起的） */
const canWithdraw = (row: ApprovalInstanceSummaryDto): boolean =>
  (row.status === 'pending' || row.status === 'suspended') &&
  row.currentNode === 0 &&
  !row.hasProcessedTask

const objectName = (code: string): string =>
  te(objectNameKey(code)) ? t(objectNameKey(code)) : code
const recordText = (row: { objectCode: string; recordLabel?: string | null }): string =>
  [objectName(row.objectCode), row.recordLabel].filter(Boolean).join(' ')
const userName = (id: string): string =>
  names.get(id) || t('ui.kernel.approval.center.unknown_user')

async function load(which: ApprovalTab, more = false): Promise<void> {
  const list = lists[which]
  try {
    await (more ? list.more() : list.reload())
    await resolve(list.items.value.map((row) => row.initiatorId))
  } catch (error) {
    notifyError(error, t)
  }
}

function switchTab(name: string | number): void {
  tab.value = name as ApprovalTab
  void load(tab.value)
}

/** 转交候选：用「只要登录」的用户候选接口，不依赖用户查看权限（ADR 0066） */
async function searchUsers(keyword: string): Promise<void> {
  try {
    users.value = (await api.basedata.lookupUsers(keyword || undefined, 1, 50)).items
  } catch (error) {
    users.value = []
    notifyError(error, t)
  }
}

function openAction(task: ApprovalTaskDto, action: ApprovalActionKind): void {
  dialogTask.value = task
  dialogAction.value = action
  if (action === 'transfer') {
    void searchUsers('')
  }
}

function closeAction(): void {
  dialogAction.value = null
  dialogTask.value = null
}

async function reloadAll(): Promise<void> {
  await Promise.all([load('todo'), load('done'), load('started')])
}

async function onConfirm(payload: {
  action: ApprovalActionKind
  comment: string
  toUserId: string | null
}): Promise<void> {
  const task = dialogTask.value
  if (!task) {
    return
  }
  const comment = payload.comment || null
  submitting.value = true
  try {
    if (payload.action === 'approve') {
      await api.kernel.approveApprovalTask(task.id, { comment })
    } else if (payload.action === 'reject') {
      await api.kernel.rejectApprovalTask(task.id, { comment })
    } else {
      await api.kernel.transferApprovalTask(task.id, { toUserId: payload.toUserId, comment })
    }
    ElMessage.success(t(`ui.kernel.approval.center.done.${payload.action}`))
    closeAction()
    await reloadAll()
  } catch (error) {
    notifyError(error, t)
    // 流程已被处理 / 不再是自己的节点等，列表已过期：关闭并刷新
    closeAction()
    await reloadAll()
  } finally {
    submitting.value = false
  }
}

async function withdraw(row: ApprovalInstanceSummaryDto): Promise<void> {
  const confirmed = await ElMessageBox.confirm(
    t('ui.kernel.approval.center.confirm_withdraw', { record: recordText(row) }),
    {
      type: 'warning',
      confirmButtonText: t('common.action.confirm'),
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
    await api.kernel.withdrawApproval(row.id)
    ElMessage.success(t('ui.kernel.approval.center.done.withdraw'))
  } catch (error) {
    notifyError(error, t)
  }
  await reloadAll()
}

onMounted(() => void load('todo'))
</script>

<template>
  <el-card :header="t('ui.kernel.approval.center.title')">
    <el-tabs :model-value="tab" @update:model-value="switchTab">
      <el-tab-pane name="todo" :label="t('ui.kernel.approval.center.tab.todo')" />
      <el-tab-pane name="done" :label="t('ui.kernel.approval.center.tab.done')" />
      <el-tab-pane name="started" :label="t('ui.kernel.approval.center.tab.started')" />
    </el-tabs>

    <el-result
      v-if="current.failed.value && current.items.value.length === 0"
      icon="error"
      :title="t('ui.kernel.approval.center.load_failed')"
    >
      <template #extra>
        <el-button type="primary" @click="load(tab)">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <template v-else>
      <el-table
        v-if="tab !== 'started'"
        v-loading="current.loading.value"
        :data="current.items.value as ApprovalTaskDto[]"
        :empty-text="t('ui.kernel.approval.center.empty')"
        row-key="id"
      >
        <el-table-column :label="t('ui.kernel.approval.center.col.record')" min-width="200">
          <template #default="{ row }">
            <el-button link type="primary" @click="progressId = asTask(row).instanceId">
              {{ recordText(asTask(row)) }}
            </el-button>
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.approval.center.col.initiator')" width="140">
          <template #default="{ row }">{{ userName(asTask(row).initiatorId) }}</template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.approval.center.col.status')" width="110">
          <template #default="{ row }">
            <el-tag :type="taskTagType(asTask(row).status)" size="small">
              {{ t(taskStatusKey(asTask(row).status)) }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column
          :label="
            t(
              tab === 'todo'
                ? 'ui.kernel.approval.center.col.received_at'
                : 'ui.kernel.approval.center.col.acted_at',
            )
          "
          width="170"
        >
          <template #default="{ row }">
            {{ formatTime(tab === 'todo' ? asTask(row).createdAt : asTask(row).actedAt) }}
          </template>
        </el-table-column>
        <el-table-column v-if="tab === 'todo'" :label="t('common.label.actions')" width="230">
          <template #default="{ row }">
            <el-button
              link
              type="primary"
              data-action="approve"
              @click="openAction(asTask(row), 'approve')"
            >
              {{ t('ui.kernel.approval.center.action.approve') }}
            </el-button>
            <el-button
              link
              type="danger"
              data-action="reject"
              @click="openAction(asTask(row), 'reject')"
            >
              {{ t('ui.kernel.approval.center.action.reject') }}
            </el-button>
            <el-button
              link
              type="primary"
              data-action="transfer"
              @click="openAction(asTask(row), 'transfer')"
            >
              {{ t('ui.kernel.approval.center.action.transfer') }}
            </el-button>
          </template>
        </el-table-column>
      </el-table>
      <el-table
        v-else
        v-loading="current.loading.value"
        :data="current.items.value as ApprovalInstanceSummaryDto[]"
        :empty-text="t('ui.kernel.approval.center.empty')"
        row-key="id"
      >
        <el-table-column :label="t('ui.kernel.approval.center.col.record')" min-width="200">
          <template #default="{ row }">
            <el-button link type="primary" @click="progressId = asInstance(row).id">
              {{ recordText(asInstance(row)) }}
            </el-button>
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.approval.center.col.status')" width="110">
          <template #default="{ row }">
            <el-tag :type="instanceTagType(asInstance(row).status)" size="small">
              {{ t(instanceStatusKey(asInstance(row).status)) }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.approval.center.col.submitted_at')" width="170">
          <template #default="{ row }">{{ formatTime(asInstance(row).submittedAt) }}</template>
        </el-table-column>
        <el-table-column :label="t('common.label.actions')" width="100">
          <template #default="{ row }">
            <el-button
              v-if="canWithdraw(asInstance(row))"
              link
              type="warning"
              data-action="withdraw"
              @click="withdraw(asInstance(row))"
            >
              {{ t('ui.kernel.approval.center.action.withdraw') }}
            </el-button>
          </template>
        </el-table-column>
      </el-table>
      <div v-if="current.hasMore.value" class="approval-center__more">
        <el-button :loading="current.loading.value" data-action="more" @click="load(tab, true)">
          {{ t('ui.kernel.approval.center.load_more') }}
        </el-button>
      </div>
    </template>

    <ApprovalActionDialog
      :action="dialogAction"
      :users="users"
      :current-user-id="currentUserId"
      :submitting="submitting"
      :search-users="searchUsers"
      @confirm="onConfirm"
      @cancel="closeAction"
    />
    <ApprovalProgressDrawer :instance-id="progressId" @close="progressId = null" />
  </el-card>
</template>

<style scoped>
.approval-center__more {
  display: flex;
  justify-content: center;
  margin-top: var(--el-spacing-md, 12px);
}
</style>
