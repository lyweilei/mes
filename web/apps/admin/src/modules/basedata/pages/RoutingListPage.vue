<script setup lang="ts">
// 工艺路线（FE-209，F-B05）：Schema 表格 + 表头/适用物料/工序行表单（Schema 渲染，标准工时由服务端公式求值、只读显示）；版本列表用抽屉。
// 页面 key basedata.routing.list，菜单路由 /basedata/routing；按钮级权限用 v-permission，状态相关的行操作按状态显示（后端状态机兜底）。
import type { FormMode, ListSchema, RecordData } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ref, shallowRef, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { listViewSource } from '@/platform/api/list-views'
import { fetchListSchema } from '@/platform/api/schemas'
import RecordChangeDrawer from '@/platform/audit/RecordChangeDrawer.vue'
import PrintButton from '@/platform/print/PrintButton.vue'
import SfTable from '@/platform/schema-table/SfTable.vue'
import { createActionsCache } from '@/platform/workflow/state-actions'
import DepartmentPickDialog from '@/platform/workflow/DepartmentPickDialog.vue'
import SfStatusActions from '@/platform/workflow/SfStatusActions.vue'
import { useSubmitWithDepartment } from '@/platform/workflow/useSubmitWithDepartment'

import RoutingFormDialog from '../components/RoutingFormDialog.vue'
import RoutingVersionsDrawer from '../components/RoutingVersionsDrawer.vue'
import { ROUTING_OBJECT, ROUTING_STATUS, routingListSource } from './routing-api'

const { t } = useI18n()
const api = useApi()
const departmentPick = useSubmitWithDepartment()
const { query } = routingListSource(api)
const views = listViewSource(api, ROUTING_OBJECT)
/** 动作按「对象 + 行状态」取并缓存：接口按状态而非按记录返回，缓存 key 与响应天然一致 */
const actionsCache = createActionsCache()
const table = useTemplateRef<InstanceType<typeof SfTable>>('table')

const schema = shallowRef<ListSchema | null>(null)
const schemaFailed = ref(false)

const formOpen = ref(false)
const formMode = ref<FormMode>('create')
const editingId = ref<string | null>(null)
const selectedIds = ref<string[]>([])
const versionsOpen = ref(false)
const versionsId = ref<string | null>(null)
const versionsCode = ref('')
const historyOpen = ref(false)
const historyId = ref<string | null>(null)

async function loadSchema(): Promise<void> {
  schemaFailed.value = false
  try {
    schema.value = await fetchListSchema(api, ROUTING_OBJECT)
  } catch (error) {
    schemaFailed.value = true
    notifyError(error, t)
  }
}

const statusOf = (row: RecordData) => String(row.values.status ?? '')
const codeOf = (row: RecordData) => String(row.values.code ?? '')
const isDraft = (row: RecordData) => statusOf(row) === ROUTING_STATUS.draft
const isActive = (row: RecordData) => statusOf(row) === ROUTING_STATUS.active
const canNewVersion = (row: RecordData) =>
  isActive(row) || statusOf(row) === ROUTING_STATUS.inactive

function runAction(row: RecordData, action: string): Promise<void> {
  return action === 'submit' ? submit(row) : deactivate(row)
}

function openForm(mode: FormMode, row?: RecordData): void {
  formMode.value = mode
  editingId.value = row?.id ?? null
  formOpen.value = true
}

function openVersions(row: RecordData): void {
  versionsId.value = row.id
  versionsCode.value = codeOf(row)
  versionsOpen.value = true
}

function viewVersion(row: RecordData): void {
  openForm('view', row)
}

function openHistory(row: RecordData): void {
  historyId.value = row.id
  historyOpen.value = true
}

async function confirmAction(
  messageKey: string,
  row: RecordData,
  danger = false,
): Promise<boolean> {
  return ElMessageBox.confirm(t(messageKey, { code: codeOf(row) }), {
    type: danger ? 'warning' : 'info',
    confirmButtonText: t('common.action.confirm'),
    cancelButtonText: t('common.action.cancel'),
  }).then(
    () => true,
    () => false,
  )
}

/** 执行一个会改变工艺路线的操作：成功提示并刷新列表，失败按错误码提示 */
async function run(task: () => Promise<string | null>): Promise<void> {
  try {
    const message = await task()
    if (message === null) {
      return // 用户取消了选择，不提示也不刷新
    }
    ElMessage.success(message)
    await table.value?.reload()
  } catch (error) {
    notifyError(error, t)
  }
}

async function remove(row: RecordData): Promise<void> {
  if (await confirmAction('ui.basedata.routing.confirm.delete', row, true)) {
    await run(async () => {
      await api.basedata.deleteRouting(row.id)
      return t('common.message.deleted')
    })
  }
}

async function submit(row: RecordData): Promise<void> {
  if (await confirmAction('ui.basedata.routing.confirm.submit', row)) {
    await run(async () => {
      const result = await departmentPick.submit((departmentId) =>
        departmentId
          ? api.basedata.submitRouting(row.id, { departmentId })
          : api.basedata.submitRouting(row.id),
      )
      if (result === null) {
        return null
      }
      return t(
        result.status === ROUTING_STATUS.active
          ? 'ui.basedata.routing.message.activated'
          : 'ui.basedata.routing.message.submitted',
      )
    })
  }
}

async function deactivate(row: RecordData): Promise<void> {
  if (await confirmAction('ui.basedata.routing.confirm.deactivate', row, true)) {
    await run(async () => {
      await api.basedata.deactivateRouting(row.id)
      return t('ui.basedata.routing.message.deactivated')
    })
  }
}

async function newVersion(row: RecordData): Promise<void> {
  if (await confirmAction('ui.basedata.routing.confirm.new_version', row)) {
    await run(async () => {
      const created = await api.basedata.createRoutingVersion(row.id)
      return t('ui.basedata.routing.message.version_created', {
        code: String(created.values.code ?? ''),
      })
    })
  }
}

void loadSchema()
</script>

<template>
  <el-card :header="t('ui.basedata.routing.title')">
    <el-result v-if="schemaFailed" icon="error" :title="t('ui.basedata.routing.schema_failed')">
      <template #extra>
        <el-button type="primary" @click="loadSchema">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <SfTable
      v-else-if="schema"
      ref="table"
      :schema="schema"
      :query="query"
      :views="views"
      selectable
      @selection-change="selectedIds = $event"
    >
      <template #toolbar>
        <el-button
          v-permission="'basedata.routing.create'"
          type="primary"
          @click="openForm('create')"
        >
          {{ t('common.action.create') }}
        </el-button>
        <PrintButton
          v-permission="'basedata.routing.view'"
          :object-code="ROUTING_OBJECT"
          :ids="selectedIds"
          @queued="table?.clearSelection()"
        />
      </template>
      <template #rowActions="{ row }">
        <el-button link type="primary" @click="openForm('view', row)">
          {{ t('common.action.view') }}
        </el-button>
        <el-button
          v-if="isDraft(row)"
          v-permission="'basedata.routing.update'"
          link
          type="primary"
          @click="openForm('edit', row)"
        >
          {{ t('common.action.edit') }}
        </el-button>
        <el-button link type="primary" @click="openVersions(row)">
          {{ t('ui.basedata.routing.action.versions') }}
        </el-button>
        <el-button
          v-if="canNewVersion(row)"
          v-permission="'basedata.routing.create'"
          link
          type="primary"
          @click="newVersion(row)"
        >
          {{ t('ui.basedata.routing.action.new_version') }}
        </el-button>
        <SfStatusActions
          :object-code="ROUTING_OBJECT"
          :state="statusOf(row)"
          :load="
            () =>
              actionsCache.load(ROUTING_OBJECT, statusOf(row), () =>
                api.basedata.getRoutingActionsByStatus(statusOf(row)),
              )
          "
          :handled="['submit', 'deactivate']"
          :dangerous="['deactivate']"
          @run="runAction(row, $event)"
        />
        <el-button v-permission="'kernel.audit.view'" link type="primary" @click="openHistory(row)">
          {{ t('ui.kernel.audit.record_title') }}
        </el-button>
        <el-button
          v-if="isDraft(row)"
          v-permission="'basedata.routing.delete'"
          link
          type="danger"
          @click="remove(row)"
        >
          {{ t('common.action.delete') }}
        </el-button>
      </template>
    </SfTable>
    <div v-else v-loading="true" class="routing-list-loading" />
    <RoutingFormDialog
      v-model:open="formOpen"
      :record-id="editingId"
      :mode="formMode"
      @saved="table?.reload()"
      @action="(action, record) => runAction(record, action)"
    />
    <RoutingVersionsDrawer
      v-model:open="versionsOpen"
      :routing-id="versionsId"
      :routing-code="versionsCode"
      @view="viewVersion"
    />
    <DepartmentPickDialog
      :open="departmentPick.open.value"
      :options="departmentPick.options.value"
      @choose="departmentPick.choose"
    />
    <RecordChangeDrawer
      v-model:open="historyOpen"
      :object-code="ROUTING_OBJECT"
      :record-id="historyId"
    />
  </el-card>
</template>

<style scoped>
.routing-list-loading {
  min-height: 200px;
}
</style>
