<script setup lang="ts">
// 审批节点编排：节点按顺序逐级审批；类型决定要填的属性，签署方式只对多人节点有意义。
import type { ApprovalNodeDto, DepartmentDto, RoleSummaryDto } from '@mes/api-client'
import { useI18n } from 'vue-i18n'

import type { UserOption } from '@/platform/api/users'

import {
  MAX_LEVEL,
  MAX_NODES,
  NODE_KINDS,
  SIGN_MODES,
  changeKind,
  emptyNode,
  hasSignMode,
  moveNode,
  type NodeKind,
} from './approval-draft'

defineProps<{
  users: readonly UserOption[]
  roles: readonly RoleSummaryDto[]
  departments: readonly DepartmentDto[]
  errors: ReadonlyMap<string, string>
}>()
const nodes = defineModel<ApprovalNodeDto[]>({ required: true })

const { t, te } = useI18n()

const roleName = (role: RoleSummaryDto): string =>
  role.nameKey && te(role.nameKey) ? t(role.nameKey) : role.name

function add(): void {
  nodes.value = [...nodes.value, emptyNode('user')]
}

function remove(index: number): void {
  nodes.value = nodes.value.filter((_, i) => i !== index)
}

function move(index: number, offset: -1 | 1): void {
  nodes.value = moveNode(nodes.value, index, offset)
}

function setKind(index: number, kind: NodeKind): void {
  nodes.value = nodes.value.map((n, i) => (i === index ? changeKind(n, kind) : n))
}

function patch(index: number, change: Partial<ApprovalNodeDto>): void {
  nodes.value = nodes.value.map((n, i) => (i === index ? { ...n, ...change } : n))
}
</script>

<template>
  <div class="approval-nodes">
    <el-empty v-if="nodes.length === 0" :description="t('ui.kernel.approval.nodes_empty')" />
    <el-card
      v-for="(node, index) in nodes"
      :key="index"
      class="approval-nodes__node"
      shadow="never"
    >
      <template #header>
        <div class="approval-nodes__header">
          <span>{{ t('ui.kernel.approval.node_title', { index: index + 1 }) }}</span>
          <span>
            <el-button
              link
              :disabled="index === 0"
              :aria-label="t('ui.kernel.approval.move_up')"
              @click="move(index, -1)"
            >
              {{ t('ui.kernel.approval.move_up') }}
            </el-button>
            <el-button
              link
              :disabled="index === nodes.length - 1"
              :aria-label="t('ui.kernel.approval.move_down')"
              @click="move(index, 1)"
            >
              {{ t('ui.kernel.approval.move_down') }}
            </el-button>
            <el-button
              link
              type="danger"
              :aria-label="t('ui.kernel.approval.remove_node')"
              @click="remove(index)"
            >
              {{ t('ui.kernel.approval.remove_node') }}
            </el-button>
          </span>
        </div>
      </template>
      <el-form label-position="top" @submit.prevent>
        <el-form-item :label="t('ui.kernel.approval.node.kind')">
          <el-select
            :model-value="node.kind"
            class="approval-nodes__field"
            @update:model-value="(v: NodeKind) => setKind(index, v)"
          >
            <el-option
              v-for="k in NODE_KINDS"
              :key="k"
              :value="k"
              :label="t(`enum.kernel.approval_node_kind.${k}`)"
            />
          </el-select>
        </el-form-item>
        <el-form-item
          v-if="node.kind === 'user'"
          :label="t('ui.kernel.approval.node.users')"
          :error="errors.get(`nodes[${index}].userIds`)"
        >
          <el-select
            :model-value="node.userIds ?? []"
            multiple
            filterable
            collapse-tags-tooltip
            class="approval-nodes__field"
            :placeholder="t('common.placeholder.select')"
            @update:model-value="(v: string[]) => patch(index, { userIds: v })"
          >
            <el-option
              v-for="u in users"
              :key="u.id"
              :value="u.id"
              :label="`${u.name}（${u.account}）`"
              :disabled="!u.isEnabled && !(node.userIds ?? []).includes(u.id)"
            />
          </el-select>
        </el-form-item>
        <el-form-item
          v-else-if="node.kind === 'role'"
          :label="t('ui.kernel.approval.node.role')"
          :error="errors.get(`nodes[${index}].roleId`)"
        >
          <el-select
            :model-value="node.roleId ?? undefined"
            filterable
            class="approval-nodes__field"
            :placeholder="t('common.placeholder.select')"
            @update:model-value="(v: string) => patch(index, { roleId: v })"
          >
            <el-option v-for="r in roles" :key="r.id" :value="r.id" :label="roleName(r)" />
          </el-select>
        </el-form-item>
        <el-form-item
          v-else-if="node.kind === 'superior'"
          :label="t('ui.kernel.approval.node.level')"
          :error="errors.get(`nodes[${index}].level`)"
        >
          <el-input-number
            :model-value="node.level ?? 1"
            :min="1"
            :max="MAX_LEVEL"
            :step="1"
            step-strictly
            @update:model-value="(v: number | undefined) => patch(index, { level: v ?? null })"
          />
          <div class="approval-nodes__hint">{{ t('ui.kernel.approval.node.level_hint') }}</div>
        </el-form-item>
        <el-form-item v-else :label="t('ui.kernel.approval.node.department')">
          <el-select
            :model-value="node.departmentId ?? undefined"
            clearable
            filterable
            class="approval-nodes__field"
            :placeholder="t('ui.kernel.approval.node.department_default')"
            @update:model-value="
              (v: string | undefined) => patch(index, { departmentId: v || null })
            "
          >
            <el-option
              v-for="d in departments"
              :key="d.id"
              :value="d.id"
              :label="d.name"
              :disabled="!d.isEnabled && node.departmentId !== d.id"
            />
          </el-select>
          <div class="approval-nodes__hint">{{ t('ui.kernel.approval.node.department_hint') }}</div>
        </el-form-item>
        <el-form-item v-if="hasSignMode(node.kind)" :label="t('ui.kernel.approval.node.sign_mode')">
          <el-radio-group
            :model-value="node.signMode ?? 'all'"
            @update:model-value="
              (v: string | number | boolean | undefined) => patch(index, { signMode: String(v) })
            "
          >
            <el-radio v-for="m in SIGN_MODES" :key="m" :value="m">
              {{ t(`enum.kernel.approval_sign_mode.${m}`) }}
            </el-radio>
          </el-radio-group>
        </el-form-item>
      </el-form>
    </el-card>
    <el-button :disabled="nodes.length >= MAX_NODES" @click="add">
      {{ t('ui.kernel.approval.add_node') }}
    </el-button>
  </div>
</template>

<style scoped>
.approval-nodes {
  display: flex;
  flex-direction: column;
  gap: var(--el-spacing-md, 12px);
  align-items: flex-start;
  width: 100%;
}

.approval-nodes__node {
  width: 100%;
}

.approval-nodes__header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.approval-nodes__field {
  width: 360px;
}

.approval-nodes__hint {
  margin-left: var(--el-spacing-md, 12px);
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}
</style>
