<script setup lang="ts">
// 通用记录页（BE-408 / FE-406）：Schema 表格 + Schema 表单 + 状态流转按钮，由 RecordPageConfig 驱动，模块不手写 CRUD 页面。
// 按钮级权限用 v-permission，权限项为 `<permission>.create / update / delete`；流转动作的权限由后端动作清单给出。
import type { ListSchema, RecordData } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { listViewSource } from '@/platform/api/list-views'
import { fetchListSchema } from '@/platform/api/schemas'
import RecordChangeDrawer from '@/platform/audit/RecordChangeDrawer.vue'
import SfTable from '@/platform/schema-table/SfTable.vue'
import { createActionsCache } from '@/platform/workflow/state-actions'
import SfStatusActions from '@/platform/workflow/SfStatusActions.vue'

import RecordFormDialog from './RecordFormDialog.vue'
import type { RecordPageConfig } from './types'

const props = defineProps<{ config: RecordPageConfig; createDisabled?: boolean }>()

const emit = defineEmits<{ saved: [] }>()
const { t } = useI18n()
const api = useApi()
const source = computed(() => props.config.source(api))
const textPrefix = computed(() => `ui.${props.config.objectCode}`)
const labelField = computed(() => props.config.labelField ?? 'code')
const views = listViewSource(api, props.config.objectCode)
const table = useTemplateRef<InstanceType<typeof SfTable>>('table')
const actionsCache = createActionsCache()

const schema = shallowRef<ListSchema | null>(null)
const schemaFailed = ref(false)
const dialogOpen = ref(false)
const historyOpen = ref(false)
const historyId = ref<string | null>(null)
const editingId = ref<string | null>(null)

const exportData = computed(() => source.value.exportData)

async function loadSchema(): Promise<void> {
  schemaFailed.value = false
  try {
    schema.value = await fetchListSchema(api, props.config.objectCode)
  } catch (error) {
    schemaFailed.value = true
    notifyError(error, t)
  }
}

function onSaved(): void {
  void table.value?.reload()
  emit('saved')
}

function openCreate(): void {
  editingId.value = null
  dialogOpen.value = true
}

function openEdit(row: RecordData): void {
  editingId.value = row.id
  dialogOpen.value = true
}

function openHistory(row: RecordData): void {
  historyId.value = row.id
  historyOpen.value = true
}

function statusOf(row: RecordData): string {
  const field = props.config.workflow?.statusField
  return field === undefined ? '' : String(row.values[field] ?? '')
}

async function ask(message: string, confirmText: string): Promise<boolean> {
  return ElMessageBox.confirm(message, {
    type: 'warning',
    confirmButtonText: confirmText,
    cancelButtonText: t('common.action.cancel'),
  }).then(
    () => true,
    () => false,
  )
}

async function remove(row: RecordData): Promise<void> {
  const removeRecord = source.value.remove
  if (removeRecord === undefined) {
    return
  }
  const label = String(row.values[labelField.value] ?? '')
  if (
    !(await ask(
      t(`${textPrefix.value}.delete_confirm`, { code: label }),
      t('common.action.delete'),
    ))
  ) {
    return
  }
  try {
    await removeRecord(row.id)
    ElMessage.success(t('common.message.deleted'))
    await table.value?.reload()
  } catch (error) {
    notifyError(error, t)
  }
}

async function runAction(row: RecordData, action: string): Promise<void> {
  const fire = source.value.fire
  if (fire === undefined) {
    return
  }
  const actionName = t(`action.${props.config.objectCode}.${action}`)
  if (
    props.config.workflow?.confirm?.includes(action) &&
    !(await ask(
      t(`${textPrefix.value}.action_confirm`, {
        action: actionName,
        code: String(row.values[labelField.value] ?? ''),
      }),
      actionName,
    ))
  ) {
    return
  }
  try {
    // 列表行不带版本号：流转前重读最新记录，用它的版本做并发检查
    const current = await source.value.get(row.id)
    await fire(row.id, action, current.version ?? 0)
    ElMessage.success(t('common.message.saved'))
    await table.value?.reload()
  } catch (error) {
    notifyError(error, t)
  }
}

/** 供包装页在页面外的操作（如启用 / 停用）完成后刷新列表 */
defineExpose({ reload: async (): Promise<void> => table.value?.reload() })

void loadSchema()
</script>

<template>
  <el-card :header="t(`${textPrefix}.title`)">
    <el-result v-if="schemaFailed" icon="error" :title="t(`${textPrefix}.schema_failed`)">
      <template #extra>
        <el-button type="primary" @click="loadSchema">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <SfTable
      v-else-if="schema"
      ref="table"
      :schema="schema"
      :query="source.query"
      :export-data="exportData"
      :views="views"
    >
      <template #toolbar>
        <slot name="toolbar" />
        <el-button
          v-permission="`${config.permission}.create`"
          type="primary"
          :disabled="createDisabled"
          @click="openCreate"
          >{{ t('common.action.create') }}</el-button
        >
      </template>
      <template #rowActions="{ row }">
        <el-button
          v-permission="`${config.permission}.update`"
          link
          type="primary"
          @click="openEdit(row)"
        >
          {{ t('common.action.edit') }}
        </el-button>
        <SfStatusActions
          v-if="config.workflow && source.loadActions"
          :object-code="config.objectCode"
          :state="statusOf(row)"
          :load="
            () =>
              actionsCache.load(config.objectCode, statusOf(row), () => source.loadActions!(row.id))
          "
          :handled="config.workflow.handled"
          :dangerous="config.workflow.confirm"
          @run="runAction(row, $event)"
        />
        <el-button v-permission="'kernel.audit.view'" link type="primary" @click="openHistory(row)">
          {{ t('ui.kernel.audit.record_title') }}
        </el-button>
        <slot name="rowActions" :row="row" />
        <el-button
          v-if="source.remove"
          v-permission="`${config.permission}.delete`"
          link
          type="danger"
          @click="remove(row)"
        >
          {{ t('common.action.delete') }}
        </el-button>
      </template>
    </SfTable>
    <div v-else v-loading="true" class="record-list-loading" />
    <RecordChangeDrawer
      v-model:open="historyOpen"
      :object-code="config.objectCode"
      :record-id="historyId"
    />
    <RecordFormDialog
      v-model:open="dialogOpen"
      :object-code="config.objectCode"
      :text-prefix="textPrefix"
      :source="source"
      :record-id="editingId"
      @saved="onSaved"
    />
  </el-card>
</template>

<style scoped>
.record-list-loading {
  min-height: 200px;
}
</style>
