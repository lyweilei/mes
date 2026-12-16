<script setup lang="ts">
// 审批进度：按节点逐级展示办理人、状态与附言；挂起的流程显示原因。
import type { ApprovalInstanceDto } from '@mes/api-client'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { useUserNames } from '@/platform/audit/useUserNames'

import {
  formatTime,
  instanceStatusKey,
  instanceTagType,
  objectNameKey,
  suspendReasonText,
  taskStatusKey,
  taskTagType,
} from './approval-format'

const props = defineProps<{ instanceId: string | null }>()
const emit = defineEmits<{ close: [] }>()

const { t, te } = useI18n()
const api = useApi()
const { names, resolve } = useUserNames()
const instance = ref<ApprovalInstanceDto | null>(null)
const loading = ref(false)
let token = 0

const visible = computed(() => props.instanceId !== null)
const userName = (id: string): string =>
  names.get(id) || t('ui.kernel.approval.center.unknown_user')
const objectName = (code: string): string =>
  te(objectNameKey(code)) ? t(objectNameKey(code)) : code
const kindText = (kind: string): string => t(`enum.kernel.approval_node_kind.${kind}`)
/** 当前处理到的节点（进行中）高亮 */
const activeStep = computed(() => {
  const current = instance.value
  if (!current) {
    return 0
  }
  return current.status === 'pending' ? current.currentNode : current.nodes.length
})

watch(
  () => props.instanceId,
  async (id) => {
    const current = ++token
    instance.value = null
    if (!id) {
      return
    }
    loading.value = true
    try {
      const loaded = await api.kernel.getApprovalInstance(id)
      if (current !== token) {
        return
      }
      instance.value = loaded
      await resolve([
        loaded.initiatorId,
        ...loaded.nodes.flatMap((n) => n.tasks.map((task) => task.assigneeId)),
      ])
    } catch (error) {
      if (current === token) {
        notifyError(error, t)
        emit('close')
      }
    } finally {
      if (current === token) {
        loading.value = false
      }
    }
  },
  { immediate: true },
)
</script>

<template>
  <el-drawer
    :model-value="visible"
    :title="t('ui.kernel.approval.center.progress')"
    size="460px"
    @close="emit('close')"
  >
    <div v-loading="loading" class="approval-progress">
      <template v-if="instance">
        <el-descriptions :column="1" border>
          <el-descriptions-item :label="t('ui.kernel.approval.center.col.object')">
            {{ objectName(instance.objectCode) }}
            {{ instance.recordLabel ?? '' }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.kernel.approval.center.col.initiator')">
            {{ userName(instance.initiatorId) }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.kernel.approval.center.col.status')">
            <el-tag :type="instanceTagType(instance.status)" size="small">
              {{ t(instanceStatusKey(instance.status)) }}
            </el-tag>
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.kernel.approval.center.col.submitted_at')">
            {{ formatTime(instance.submittedAt) }}
          </el-descriptions-item>
        </el-descriptions>
        <el-alert
          v-if="instance.suspendReason"
          class="approval-progress__reason"
          type="error"
          :closable="false"
          :title="suspendReasonText(t, instance.suspendReason)"
        />
        <el-steps direction="vertical" :active="activeStep" class="approval-progress__steps">
          <el-step
            v-for="node in instance.nodes"
            :key="node.index"
            :title="
              t('ui.kernel.approval.node_title', { index: node.index + 1 }) +
              ' · ' +
              kindText(node.kind)
            "
          >
            <template #description>
              <div v-for="task in node.tasks" :key="task.id" class="approval-progress__task">
                <span>{{ userName(task.assigneeId) }}</span>
                <el-tag :type="taskTagType(task.status)" size="small">
                  {{ t(taskStatusKey(task.status)) }}
                </el-tag>
                <span class="approval-progress__time">{{ formatTime(task.actedAt) }}</span>
                <div v-if="task.comment" class="approval-progress__comment">{{ task.comment }}</div>
              </div>
            </template>
          </el-step>
        </el-steps>
      </template>
    </div>
  </el-drawer>
</template>

<style scoped>
.approval-progress {
  min-height: 160px;
}

.approval-progress__reason {
  margin-top: var(--el-spacing-md, 12px);
}

.approval-progress__steps {
  margin-top: var(--el-spacing-lg, 24px);
}

.approval-progress__task {
  display: flex;
  flex-wrap: wrap;
  gap: var(--el-spacing-sm, 8px);
  align-items: center;
  margin-bottom: var(--el-spacing-sm, 8px);
}

.approval-progress__time,
.approval-progress__comment {
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}

.approval-progress__comment {
  width: 100%;
}
</style>
