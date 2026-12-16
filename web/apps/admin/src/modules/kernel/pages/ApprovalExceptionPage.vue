<script setup lang="ts">
// 异常流程处理（FE-207，F-K13）：管理员查看因找不到审批人而挂起的流程及原因，一键打回发起人。
// 列表接口按游标分页（最早的在前），「加载更多」追加；需要 kernel.approval.manage（菜单与接口都按此校验）。
import type { ApprovalInstanceSummaryDto } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { useUserNames } from '@/platform/audit/useUserNames'

import ApprovalProgressDrawer from '../components/ApprovalProgressDrawer.vue'
import { formatTime, objectNameKey, suspendReasonText } from '../components/approval-format'
import { useCursorList } from '../components/useCursorList'

const { t, te } = useI18n()
const api = useApi()
const { names, resolve } = useUserNames()

const list = useCursorList((cursor) => api.kernel.listApprovalSuspended(undefined, cursor))
const progressId = ref<string | null>(null)
const returningId = ref<string | null>(null)

const asInstance = (row: unknown): ApprovalInstanceSummaryDto => row as ApprovalInstanceSummaryDto

const objectName = (code: string): string =>
  te(objectNameKey(code)) ? t(objectNameKey(code)) : code
const recordText = (row: ApprovalInstanceSummaryDto): string =>
  [objectName(row.objectCode), row.recordLabel].filter(Boolean).join(' ')
const userName = (id: string): string =>
  names.get(id) || t('ui.kernel.approval.center.unknown_user')
const reasonText = (row: ApprovalInstanceSummaryDto): string => {
  if (!row.suspendReason) {
    return t('ui.kernel.approval.exception.reason_unknown')
  }
  // 原因键不在资源文件里（后端新增原因而前端未同步）时显示未记录，不把裸键展示给用户
  return te(`ui.kernel.approval.reason.${row.suspendReason.key}`)
    ? suspendReasonText(t, row.suspendReason)
    : t('ui.kernel.approval.exception.reason_unknown')
}

async function load(more = false): Promise<void> {
  try {
    await (more ? list.more() : list.reload())
    await resolve(list.items.value.map((row) => row.initiatorId))
  } catch (error) {
    notifyError(error, t)
  }
}

async function returnToInitiator(row: ApprovalInstanceSummaryDto): Promise<void> {
  const confirmed = await ElMessageBox.confirm(
    t('ui.kernel.approval.exception.confirm_return', { record: recordText(row) }),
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
  returningId.value = row.id
  try {
    await api.kernel.returnApprovalToInitiator(row.id)
    ElMessage.success(t('ui.kernel.approval.exception.done'))
  } catch (error) {
    notifyError(error, t)
  } finally {
    returningId.value = null
  }
  // 成功或失败（如已被他人处理）后都刷新，列表以服务端为准
  await load()
}

onMounted(() => void load())
</script>

<template>
  <el-card :header="t('ui.kernel.approval.exception.title')">
    <el-alert
      type="info"
      :closable="false"
      show-icon
      :title="t('ui.kernel.approval.exception.hint')"
      class="approval-exception__hint"
    />
    <el-result
      v-if="list.failed.value && list.items.value.length === 0"
      icon="error"
      :title="t('ui.kernel.approval.exception.load_failed')"
    >
      <template #extra>
        <el-button type="primary" @click="load()">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <template v-else>
      <el-table
        v-loading="list.loading.value"
        :data="list.items.value as ApprovalInstanceSummaryDto[]"
        :empty-text="t('ui.kernel.approval.exception.empty')"
        row-key="id"
      >
        <el-table-column :label="t('ui.kernel.approval.exception.col.record')" min-width="200">
          <template #default="{ row }">
            <el-button link type="primary" @click="progressId = asInstance(row).id">
              {{ recordText(asInstance(row)) }}
            </el-button>
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.approval.exception.col.initiator')" width="140">
          <template #default="{ row }">{{ userName(asInstance(row).initiatorId) }}</template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.approval.exception.col.reason')" min-width="260">
          <template #default="{ row }">
            <span data-field="reason">{{ reasonText(asInstance(row)) }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.approval.exception.col.submitted_at')" width="170">
          <template #default="{ row }">{{ formatTime(asInstance(row).submittedAt) }}</template>
        </el-table-column>
        <el-table-column :label="t('common.label.actions')" width="120">
          <template #default="{ row }">
            <el-button
              link
              type="warning"
              data-action="return"
              :loading="returningId === asInstance(row).id"
              @click="returnToInitiator(asInstance(row))"
            >
              {{ t('ui.kernel.approval.exception.action.return') }}
            </el-button>
          </template>
        </el-table-column>
      </el-table>
      <div v-if="list.hasMore.value" class="approval-exception__more">
        <el-button :loading="list.loading.value" data-action="more" @click="load(true)">
          {{ t('ui.kernel.approval.exception.load_more') }}
        </el-button>
      </div>
    </template>

    <ApprovalProgressDrawer :instance-id="progressId" @close="progressId = null" />
  </el-card>
</template>

<style scoped>
.approval-exception__hint {
  margin-bottom: var(--el-spacing-md, 12px);
}

.approval-exception__more {
  display: flex;
  justify-content: center;
  margin-top: var(--el-spacing-md, 12px);
}
</style>
