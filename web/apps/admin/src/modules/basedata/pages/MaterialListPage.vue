<script setup lang="ts">
// 物料（FE-110，F-B03）：Schema 表格 + Schema 表单渲染，页面只写工具栏与行操作插槽、删除确认。
// 页面 key basedata.material.list，菜单路由 /basedata/material；按钮级权限用 v-permission。
import type { ListSchema, RecordData } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ref, shallowRef, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { listViewSource } from '@/platform/api/list-views'
import RecordChangeDrawer from '@/platform/audit/RecordChangeDrawer.vue'
import { fetchListSchema } from '@/platform/api/schemas'
import ImportButton from '@/platform/import-wizard/ImportButton.vue'
import PrintButton from '@/platform/print/PrintButton.vue'
import SfTable from '@/platform/schema-table/SfTable.vue'
import { createActionsCache } from '@/platform/workflow/state-actions'
import SfStatusActions from '@/platform/workflow/SfStatusActions.vue'

import MaterialFormDialog from './MaterialFormDialog.vue'
import { MATERIAL_OBJECT, materialListSource } from './material-api'

const { t } = useI18n()
const api = useApi()
const { query, exportData } = materialListSource(api)
const views = listViewSource(api, MATERIAL_OBJECT)
/** 动作按「对象 + 行状态」取并缓存：接口按状态而非按记录返回，缓存 key 与响应天然一致 */
const actionsCache = createActionsCache()
const table = useTemplateRef<InstanceType<typeof SfTable>>('table')

const schema = shallowRef<ListSchema | null>(null)
const schemaFailed = ref(false)
const dialogOpen = ref(false)
const historyOpen = ref(false)
const historyId = ref<string | null>(null)
const editingId = ref<string | null>(null)
const selectedIds = ref<string[]>([])

async function loadSchema(): Promise<void> {
  schemaFailed.value = false
  try {
    schema.value = await fetchListSchema(api, MATERIAL_OBJECT)
  } catch (error) {
    schemaFailed.value = true
    notifyError(error, t)
  }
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

async function remove(row: RecordData): Promise<void> {
  const confirmed = await ElMessageBox.confirm(
    t('ui.basedata.material.delete_confirm', { code: String(row.values.code ?? '') }),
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
    await api.basedata.deleteMaterial(row.id)
    ElMessage.success(t('common.message.deleted'))
    await table.value?.reload()
  } catch (error) {
    notifyError(error, t)
  }
}

const statusOf = (row: RecordData) => String(row.values.status ?? '')

/**
 * 启用 / 停用（状态机动作，ADR 0092）：确认后以最新版本号调用；列表行不一定带版本号，先取一次详情。
 * 失败（如并发修改、无权限）按错误码提示。
 */
async function runAction(row: RecordData, action: string): Promise<void> {
  const code = String(row.values.code ?? '')
  const confirmed = await ElMessageBox.confirm(
    t(`ui.basedata.material.confirm.${action}`, { code }),
    {
      type: action === 'disable' ? 'warning' : 'info',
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
    const current = await api.basedata.getMaterial(row.id)
    const body = { version: current.version ?? 0 }
    await (action === 'disable'
      ? api.basedata.disableMaterial(row.id, body)
      : api.basedata.enableMaterial(row.id, body))
    ElMessage.success(t(`ui.basedata.material.message.${action}d`))
    await table.value?.reload()
  } catch (error) {
    notifyError(error, t)
  }
}

void loadSchema()
</script>

<template>
  <el-card :header="t('ui.basedata.material.title')">
    <el-result v-if="schemaFailed" icon="error" :title="t('ui.basedata.material.schema_failed')">
      <template #extra>
        <el-button type="primary" @click="loadSchema">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <SfTable
      v-else-if="schema"
      ref="table"
      :schema="schema"
      :query="query"
      :export-data="exportData"
      :views="views"
      selectable
      @selection-change="selectedIds = $event"
    >
      <template #toolbar>
        <el-button v-permission="'basedata.material.create'" type="primary" @click="openCreate">{{
          t('common.action.create')
        }}</el-button>
        <ImportButton
          v-permission="'basedata.material.create'"
          :object-code="MATERIAL_OBJECT"
          @imported="table?.reload()"
        />
        <PrintButton
          v-permission="'basedata.material.view'"
          :object-code="MATERIAL_OBJECT"
          :ids="selectedIds"
          @queued="table?.clearSelection()"
        />
      </template>
      <template #rowActions="{ row }">
        <el-button
          v-permission="'basedata.material.update'"
          link
          type="primary"
          @click="openEdit(row)"
        >
          {{ t('common.action.edit') }}
        </el-button>
        <SfStatusActions
          :object-code="MATERIAL_OBJECT"
          :state="statusOf(row)"
          :load="
            () =>
              actionsCache.load(MATERIAL_OBJECT, statusOf(row), () =>
                api.basedata.getMaterialActionsByStatus(statusOf(row)),
              )
          "
          :handled="['enable', 'disable']"
          :dangerous="['disable']"
          @run="runAction(row, $event)"
        />
        <el-button v-permission="'kernel.audit.view'" link type="primary" @click="openHistory(row)">
          {{ t('ui.kernel.audit.record_title') }}
        </el-button>
        <el-button
          v-permission="'basedata.material.delete'"
          link
          type="danger"
          @click="remove(row)"
        >
          {{ t('common.action.delete') }}
        </el-button>
      </template>
    </SfTable>
    <div v-else v-loading="true" class="material-list-loading" />
    <RecordChangeDrawer
      v-model:open="historyOpen"
      :object-code="MATERIAL_OBJECT"
      :record-id="historyId"
    />
    <MaterialFormDialog v-model:open="dialogOpen" :record-id="editingId" @saved="table?.reload()" />
  </el-card>
</template>

<style scoped>
.material-list-loading {
  min-height: 200px;
}
</style>
