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

import MaterialFormDialog from './MaterialFormDialog.vue'
import { MATERIAL_OBJECT, materialListSource } from './material-api'

const { t } = useI18n()
const api = useApi()
const { query, exportData } = materialListSource(api)
const views = listViewSource(api, MATERIAL_OBJECT)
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
