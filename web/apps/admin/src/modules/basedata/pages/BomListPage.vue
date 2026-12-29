<script setup lang="ts">
// BOM（FE-210，F-B06）：基于通用列表骨架 SfListPage；表头 / 明细子表表单（Schema 渲染）、多级展开、反查是 Schema 表达不了的部分，用对话框 / 抽屉组件。
// 页面 key basedata.bom.list，菜单路由 /basedata/bom；按钮级权限用 v-permission，状态相关的行操作按 BOM 状态显示（后端状态机兜底）。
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

import BomExpandDrawer from '../components/BomExpandDrawer.vue'
import BomFormDialog from '../components/BomFormDialog.vue'
import BomWhereUsedDrawer from '../components/BomWhereUsedDrawer.vue'
import { BOM_OBJECT, BOM_STATUS, bomListSource } from './bom-api'

const { t } = useI18n()
const api = useApi()
const departmentPick = useSubmitWithDepartment()
const { query } = bomListSource(api)
const views = listViewSource(api, BOM_OBJECT)
const quick = useQuickQuery()
/** 动作按「对象 + 行状态」取并缓存：接口按状态而非按记录返回，缓存 key 与响应天然一致 */
const actionsCache = createActionsCache()
const list = useTemplateRef<InstanceType<typeof SfListPage>>('list')

const viewOpen = ref(false)
const viewId = ref<string | null>(null)
const expandOpen = ref(false)
const expandId = ref<string | null>(null)
const expandCode = ref('')
const whereUsedOpen = ref(false)
const whereUsedMaterial = ref<string | null>(null)
const whereUsedLabel = ref('')

const statusOf = (row: RecordData) => String(row.values.status ?? '')
const codeOf = (row: RecordData) => String(row.values.code ?? '')
const isDraft = (row: RecordData) => statusOf(row) === BOM_STATUS.draft
const isActive = (row: RecordData) => statusOf(row) === BOM_STATUS.active
const canNewVersion = (row: RecordData) => isActive(row) || statusOf(row) === BOM_STATUS.inactive

function openView(row: RecordData): void {
  viewId.value = row.id
  viewOpen.value = true
}

function openExpand(row: RecordData): void {
  expandId.value = row.id
  expandCode.value = codeOf(row)
  expandOpen.value = true
}

function openWhereUsed(row?: RecordData): void {
  const parent = row?.values.parentMaterialId
  whereUsedMaterial.value = typeof parent === 'string' ? parent : null
  const label = row?.display?.parentMaterialId
  whereUsedLabel.value = typeof label === 'string' ? label : ''
  whereUsedOpen.value = true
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

/** 执行一个会改变 BOM 的操作：成功提示并刷新列表，失败按错误码提示 */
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
  if (await confirmAction('ui.basedata.bom.confirm.submit', row)) {
    await run(async () => {
      const result = await departmentPick.submit((departmentId) =>
        departmentId
          ? api.basedata.submitBom(row.id, { departmentId })
          : api.basedata.submitBom(row.id),
      )
      if (result === null) {
        return null
      }
      return t(
        result.status === BOM_STATUS.active
          ? 'ui.basedata.bom.message.activated'
          : 'ui.basedata.bom.message.submitted',
      )
    })
  }
}

async function deactivate(row: RecordData): Promise<void> {
  if (await confirmAction('ui.basedata.bom.confirm.deactivate', row, true)) {
    await run(async () => {
      await api.basedata.deactivateBom(row.id)
      return t('ui.basedata.bom.message.deactivated')
    })
  }
}

function runAction(row: RecordData, action: string): Promise<void> {
  return action === 'submit' ? submit(row) : deactivate(row)
}

async function newVersion(row: RecordData): Promise<void> {
  if (await confirmAction('ui.basedata.bom.confirm.new_version', row)) {
    await run(async () => {
      const created = await api.basedata.createBomVersion(row.id)
      return t('ui.basedata.bom.message.version_created', {
        code: String(created.values.code ?? ''),
      })
    })
  }
}
</script>

<template>
  <SfListPage
    ref="list"
    :object-code="BOM_OBJECT"
    permission="basedata.bom"
    i18n-prefix="ui.basedata.bom"
    :query="(request) => query({ ...request, filters: quick.combine(request.filters) })"
    :on-schema="quick.restore"
    :remove-record="(id) => api.basedata.deleteBom(id)"
    :record-code="codeOf"
    :row-guard="{ edit: isDraft, remove: isDraft }"
    :printable="false"
    collapse-actions
  >
    <template #filters="filters">
      <SfQueryFilters v-bind="filters" :views="views" :query="query" :quick="quick" />
    </template>
    <template #toolbar>
      <el-button @click="openWhereUsed()">{{ t('ui.basedata.bom.action.where_used') }}</el-button>
    </template>
    <template #rowActions="{ row }">
      <el-button link type="primary" @click="openView(row)">
        {{ t('common.action.view') }}
      </el-button>
      <SfStatusActions
        :object-code="BOM_OBJECT"
        :state="statusOf(row)"
        :load="
          () =>
            actionsCache.load(BOM_OBJECT, statusOf(row), () =>
              api.basedata.getBomActionsByStatus(statusOf(row)),
            )
        "
        :handled="['submit', 'deactivate']"
        :dangerous="['deactivate']"
        @run="runAction(row, $event)"
      />
      <el-button link type="primary" @click="openExpand(row)">
        {{ t('ui.basedata.bom.action.expand') }}
      </el-button>
      <el-button link type="primary" @click="openWhereUsed(row)">
        {{ t('ui.basedata.bom.action.where_used_parent') }}
      </el-button>
      <el-button
        v-if="canNewVersion(row)"
        v-permission="'basedata.bom.create'"
        link
        type="primary"
        @click="newVersion(row)"
      >
        {{ t('ui.basedata.bom.action.new_version') }}
      </el-button>
    </template>
    <template #form="{ recordId, open, setOpen, saved }">
      <BomFormDialog
        :open="open"
        :record-id="recordId"
        :mode="recordId ? 'edit' : 'create'"
        @update:open="setOpen"
        @saved="saved"
        @action="(action, record) => runAction(record, action)"
      />
    </template>
  </SfListPage>
  <BomFormDialog
    v-model:open="viewOpen"
    :record-id="viewId"
    mode="view"
    @action="(action, record) => runAction(record, action)"
  />
  <BomExpandDrawer v-model:open="expandOpen" :bom-id="expandId" :bom-code="expandCode" />
  <BomWhereUsedDrawer
    v-model:open="whereUsedOpen"
    :material-id="whereUsedMaterial"
    :material-label="whereUsedLabel"
  />
  <DepartmentPickDialog
    :open="departmentPick.open.value"
    :options="departmentPick.options.value"
    @choose="departmentPick.choose"
  />
</template>
