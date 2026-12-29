<script setup lang="ts">
// 工艺路线（FE-209，F-B05）：基于通用列表骨架 SfListPage；表头 / 适用物料 / 工序行表单（Schema 渲染，标准工时由服务端公式求值、只读显示）用对话框，版本列表用抽屉。
// 页面 key basedata.routing.list，菜单路由 /basedata/routing；按钮级权限用 v-permission，状态相关的行操作按状态显示（后端状态机兜底）。
import type { RecordData } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ref, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { listViewSource } from '@/platform/api/list-views'
import SfListPage from '@/platform/schema-table/SfListPage.vue'
import SfQueryFilters from '@/platform/schema-table/SfQueryFilters.vue'
import { useQuickQuery } from '@/platform/schema-table/use-quick-query'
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
const quick = useQuickQuery()
/** 动作按「对象 + 行状态」取并缓存：接口按状态而非按记录返回，缓存 key 与响应天然一致 */
const actionsCache = createActionsCache()
const list = useTemplateRef<InstanceType<typeof SfListPage>>('list')

const viewOpen = ref(false)
const viewId = ref<string | null>(null)
const versionsOpen = ref(false)
const versionsId = ref<string | null>(null)
const versionsCode = ref('')

const statusOf = (row: RecordData) => String(row.values.status ?? '')
const codeOf = (row: RecordData) => String(row.values.code ?? '')
const isDraft = (row: RecordData) => statusOf(row) === ROUTING_STATUS.draft
const isActive = (row: RecordData) => statusOf(row) === ROUTING_STATUS.active
const canNewVersion = (row: RecordData) =>
  isActive(row) || statusOf(row) === ROUTING_STATUS.inactive

function openView(row: { id: string }): void {
  viewId.value = row.id
  viewOpen.value = true
}

function openVersions(row: RecordData): void {
  versionsId.value = row.id
  versionsCode.value = codeOf(row)
  versionsOpen.value = true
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
    await list.value?.reload()
  } catch (error) {
    notifyError(error, t)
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

function runAction(row: RecordData, action: string): Promise<void> {
  return action === 'submit' ? submit(row) : deactivate(row)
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
</script>

<template>
  <SfListPage
    ref="list"
    :object-code="ROUTING_OBJECT"
    permission="basedata.routing"
    i18n-prefix="ui.basedata.routing"
    :query="(request) => query({ ...request, filters: quick.combine(request.filters) })"
    :on-schema="quick.restore"
    :remove-record="(id) => api.basedata.deleteRouting(id)"
    :record-code="codeOf"
    :row-guard="{ edit: isDraft, remove: isDraft }"
    collapse-actions
  >
    <template #filters="filters">
      <SfQueryFilters v-bind="filters" :views="views" :query="query" :quick="quick" />
    </template>
    <template #rowActions="{ row }">
      <el-button link type="primary" @click="openView(row)">
        {{ t('common.action.view') }}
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
    </template>
    <template #form="{ recordId, open, setOpen, saved }">
      <RoutingFormDialog
        :open="open"
        :record-id="recordId"
        :mode="recordId ? 'edit' : 'create'"
        @update:open="setOpen"
        @saved="saved"
        @action="(action, record) => runAction(record, action)"
      />
    </template>
  </SfListPage>
  <RoutingFormDialog
    v-model:open="viewOpen"
    :record-id="viewId"
    mode="view"
    @action="(action, record) => runAction(record, action)"
  />
  <RoutingVersionsDrawer
    v-model:open="versionsOpen"
    :routing-id="versionsId"
    :routing-code="versionsCode"
    @view="openView"
  />
  <DepartmentPickDialog
    :open="departmentPick.open.value"
    :options="departmentPick.options.value"
    @choose="departmentPick.choose"
  />
</template>
