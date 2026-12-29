<script setup lang="ts">
// 物料（FE-110，F-B03）：Schema 表格 + Schema 表单渲染，页面只写工具栏与行操作插槽、删除确认。
// 页面 key basedata.material.list，菜单路由 /basedata/material；按钮级权限用 v-permission。
import {
  CirclePlusFilled,
  Clock,
  Document,
  Delete,
  EditPen,
  RefreshLeft,
  Upload,
} from '@element-plus/icons-vue'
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

import MaterialBatchEditDialog from './MaterialBatchEditDialog.vue'
import MaterialFilters from './MaterialFilters.vue'
import MaterialFormDialog from './MaterialFormDialog.vue'
import { MATERIAL_OBJECT, materialListSource } from './material-api'
import { useMaterialQuery } from './use-material-query'

const { t } = useI18n()
const api = useApi()
const { query, exportData } = materialListSource(api)
const quick = useMaterialQuery()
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
    const next = await fetchListSchema(api, MATERIAL_OBJECT)
    quick.restore(next)
    schema.value = next
  } catch (error) {
    schemaFailed.value = true
    notifyError(error, t)
  }
}

const deleting = ref(false)
const batchIds = ref<string[]>([])

function editSelected(): void {
  const [first] = selectedIds.value
  if (!first) return
  if (selectedIds.value.length > 1) {
    if (selectedIds.value.length > 1000) {
      ElMessage.warning(t('ui.basedata.material.batch.limit'))
      return
    }
    batchIds.value = [...selectedIds.value]
    return
  }
  editingId.value = first
  dialogOpen.value = true
}

function onSaved(): void {
  void table.value?.reload()
  table.value?.clearSelection()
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

async function remove(row?: RecordData): Promise<void> {
  const ids = row ? [row.id] : [...selectedIds.value]
  if (!ids.length || deleting.value) return
  const confirmed = await ElMessageBox.confirm(
    row
      ? t('ui.basedata.material.delete_confirm', { code: String(row.values.code ?? '') })
      : t('ui.basedata.material.batch.delete', { count: ids.length }),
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
  deleting.value = true
  let done = 0
  try {
    for (const id of ids) {
      await api.basedata.deleteMaterial(id)
      done++
    }
    ElMessage.success(t('common.message.deleted'))
  } catch (error) {
    if (done)
      ElMessage.warning(t('ui.basedata.material.batch.partial', { done, count: ids.length }))
    notifyError(error, t)
  } finally {
    deleting.value = false
    if (done) {
      if (!row || selectedIds.value.includes(row.id)) table.value?.clearSelection()
      await table.value?.reload()
    }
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
  <el-card
    class="material-list"
    shadow="never"
    role="region"
    :aria-label="t('ui.basedata.material.title')"
  >
    <el-result v-if="schemaFailed" icon="error" :title="t('ui.basedata.material.schema_failed')">
      <template #extra>
        <el-button type="primary" @click="loadSchema">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <SfTable
      v-else-if="schema"
      ref="table"
      :schema="schema"
      :query="(request) => query({ ...request, filters: quick.combine(request.filters) })"
      :export-data="
        (request) => exportData({ ...request, filters: quick.combine(request.filters) })
      "
      selectable
      enhanced
      :new-default-fields="['createdBy', 'createdAt', 'updatedBy', 'updatedAt']"
      @selection-change="selectedIds = $event"
    >
      <template #filters="filters">
        <MaterialFilters
          v-bind="filters"
          :schema="schema"
          :views="views"
          :query="query"
          :quick="quick"
        />
      </template>
      <template #toolbar>
        <el-button
          v-permission="'basedata.material.create'"
          :icon="CirclePlusFilled"
          type="primary"
          @click="openCreate"
          >{{ t('ui.basedata.material.create') }}</el-button
        >
      </template>
      <template #afterExport>
        <ImportButton
          v-permission="'basedata.material.create'"
          show-icon
          :object-code="MATERIAL_OBJECT"
          @imported="table?.reload()"
        />
      </template>
      <template #toolbarEnd>
        <el-button
          v-permission="'kernel.audit.view'"
          text
          :icon="Document"
          @click="
            $router.push({
              path: '/kernel/audit',
              query: { objectCode: MATERIAL_OBJECT, action: 'import' },
            })
          "
        >
          {{ t('ui.kernel.schema_table.action.import_log') }}
        </el-button>
        <el-button
          v-permission="'kernel.audit.view'"
          text
          :icon="Clock"
          @click="$router.push({ path: '/kernel/audit', query: { objectCode: MATERIAL_OBJECT } })"
        >
          {{ t('ui.kernel.schema_table.action.audit_log') }}
        </el-button>
      </template>
      <template v-if="selectedIds.length" #selection="{ canExport, exportSelected }">
        <span class="batch-count">{{
          t('ui.basedata.material.batch.selected', { count: selectedIds.length })
        }}</span>
        <el-button v-if="canExport" :icon="Upload" @click="exportSelected">{{
          t('common.action.export')
        }}</el-button>
        <PrintButton
          v-permission="'basedata.material.view'"
          compact
          :object-code="MATERIAL_OBJECT"
          :ids="selectedIds"
          @queued="table?.clearSelection()"
        />
        <el-button
          v-permission="'basedata.material.update'"
          :icon="EditPen"
          :disabled="deleting"
          @click="editSelected"
          >{{ t('ui.basedata.material.batch.edit') }}</el-button
        >
        <el-button
          v-permission="'basedata.material.delete'"
          :icon="Delete"
          class="batch-delete"
          :loading="deleting"
          @click="remove()"
          >{{ t('common.action.delete') }}</el-button
        >
        <span class="batch-cancel"
          ><el-button :icon="RefreshLeft" :disabled="deleting" @click="table?.clearSelection()">{{
            t('ui.basedata.material.batch.cancel')
          }}</el-button></span
        >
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
    <div v-else v-loading="true" class="material-list-loading tw:min-h-[200px]" />
    <RecordChangeDrawer
      hide-create
      v-model:open="historyOpen"
      :object-code="MATERIAL_OBJECT"
      :record-id="historyId"
    />
    <MaterialBatchEditDialog
      v-if="batchIds.length"
      :ids="batchIds"
      @close="batchIds = []"
      @saved="onSaved"
    />
    <MaterialFormDialog
      :key="editingId ?? 'create'"
      v-model:open="dialogOpen"
      :record-id="editingId"
      @saved="onSaved"
    />
  </el-card>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

/* 物料表格自行横向滚动，避免全局桌面最小宽度把固定操作列推到屏幕外。 */
:global(html:has(.el-main > .material-list)),
:global(body:has(.el-main > .material-list)) {
  min-width: 0;
}

:global(.admin-layout:has(.el-main > .material-list)) {
  height: 100dvh;
}

:global(.el-main:has(> .material-list)) {
  padding: 0;
}

.material-list {
  @apply tw:box-border tw:flex tw:h-full tw:flex-col;
  border: 0;
  border-radius: 0;
  overflow: auto;
}

.material-list > :deep(.el-card__body) {
  @apply tw:flex tw:flex-1 tw:flex-col;
  padding: 0 24px 16px;
}
.batch-count {
  padding: 0 16px 0 8px;
  font-size: var(--el-font-size-base);
}

.batch-delete {
  --el-button-text-color: var(--el-color-danger);
  --el-button-border-color: var(--el-color-danger);
  --el-button-hover-text-color: var(--el-color-danger);
  --el-button-hover-border-color: var(--el-color-danger);
  --el-button-hover-bg-color: var(--el-color-danger-light-9);
}

.batch-cancel {
  margin-left: auto;
}
</style>
