<script setup lang="ts">
// BOM（FE-210，F-B06）：Schema 表格 + 表头/明细子表表单（Schema 渲染）；多级展开、反查是 Schema 表达不了的部分，用抽屉组件。
// 页面 key basedata.bom.list，菜单路由 /basedata/bom；按钮级权限用 v-permission，状态相关的行操作按 BOM 状态显示（后端状态机兜底）。
import { isProblemDetails } from '@mes/api-client'
import type { FormMode, ListSchema, RecordData } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ref, shallowRef, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { listViewSource } from '@/platform/api/list-views'
import { fetchListSchema } from '@/platform/api/schemas'
import RecordChangeDrawer from '@/platform/audit/RecordChangeDrawer.vue'
import SfTable from '@/platform/schema-table/SfTable.vue'

import BomExpandDrawer from '../components/BomExpandDrawer.vue'
import BomSubmitDepartmentDialog from '../components/BomSubmitDepartmentDialog.vue'
import BomFormDialog from '../components/BomFormDialog.vue'
import BomWhereUsedDrawer from '../components/BomWhereUsedDrawer.vue'
import { BOM_OBJECT, BOM_STATUS, bomListSource, referenceLookup } from './bom-api'

/** 发起人属于多个部门，需选择发起部门（kernel.approval.department_required） */
const DEPARTMENT_REQUIRED = 'kernel.approval.department_required'

const { t } = useI18n()
const api = useApi()
const { query } = bomListSource(api)
const lookup = referenceLookup(api)
const views = listViewSource(api, BOM_OBJECT)
const table = useTemplateRef<InstanceType<typeof SfTable>>('table')

const schema = shallowRef<ListSchema | null>(null)
const schemaFailed = ref(false)

const formOpen = ref(false)
const formMode = ref<FormMode>('create')
const editingId = ref<string | null>(null)
const expandOpen = ref(false)
const expandId = ref<string | null>(null)
const expandCode = ref('')
const whereUsedOpen = ref(false)
const whereUsedMaterial = ref<string | null>(null)
const whereUsedLabel = ref('')
const historyOpen = ref(false)
const historyId = ref<string | null>(null)
const departmentOpen = ref(false)
const submitting = shallowRef<RecordData | null>(null)

async function loadSchema(): Promise<void> {
  schemaFailed.value = false
  try {
    schema.value = await fetchListSchema(api, BOM_OBJECT)
  } catch (error) {
    schemaFailed.value = true
    notifyError(error, t)
  }
}

const statusOf = (row: RecordData) => String(row.values.status ?? '')
const codeOf = (row: RecordData) => String(row.values.code ?? '')
const isDraft = (row: RecordData) => statusOf(row) === BOM_STATUS.draft
const isActive = (row: RecordData) => statusOf(row) === BOM_STATUS.active
const canNewVersion = (row: RecordData) => isActive(row) || statusOf(row) === BOM_STATUS.inactive

function openForm(mode: FormMode, row?: RecordData): void {
  formMode.value = mode
  editingId.value = row?.id ?? null
  formOpen.value = true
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

/** 执行一个会改变 BOM 的操作：成功提示并刷新列表，失败按错误码提示 */
async function run(task: () => Promise<string>): Promise<void> {
  try {
    ElMessage.success(await task())
    await table.value?.reload()
  } catch (error) {
    notifyError(error, t)
  }
}

async function remove(row: RecordData): Promise<void> {
  if (await confirmAction('ui.basedata.bom.confirm.delete', row, true)) {
    await run(async () => {
      await api.basedata.deleteBom(row.id)
      return t('common.message.deleted')
    })
  }
}

async function submit(row: RecordData): Promise<void> {
  if (await confirmAction('ui.basedata.bom.confirm.submit', row)) {
    await doSubmit(row)
  }
}

/** 提交审核；后端要求选择发起部门时弹出选择，选定后带上部门重新提交 */
async function doSubmit(row: RecordData, departmentId?: string): Promise<void> {
  try {
    const result = await api.basedata.submitBom(row.id, { departmentId })
    ElMessage.success(
      t(
        result.status === BOM_STATUS.active
          ? 'ui.basedata.bom.message.activated'
          : 'ui.basedata.bom.message.submitted',
      ),
    )
    await table.value?.reload()
  } catch (error) {
    if (isProblemDetails(error) && error.code === DEPARTMENT_REQUIRED && !departmentId) {
      submitting.value = row
      departmentOpen.value = true
      return
    }
    notifyError(error, t)
  }
}

function submitWithDepartment(departmentId: string): void {
  if (submitting.value) {
    void doSubmit(submitting.value, departmentId)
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

void loadSchema()
</script>

<template>
  <el-card :header="t('ui.basedata.bom.title')">
    <el-result v-if="schemaFailed" icon="error" :title="t('ui.basedata.bom.schema_failed')">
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
      :lookup="lookup"
    >
      <template #toolbar>
        <el-button v-permission="'basedata.bom.create'" type="primary" @click="openForm('create')">
          {{ t('common.action.create') }}
        </el-button>
        <el-button @click="openWhereUsed()">{{ t('ui.basedata.bom.action.where_used') }}</el-button>
      </template>
      <template #rowActions="{ row }">
        <el-button link type="primary" @click="openForm('view', row)">
          {{ t('common.action.view') }}
        </el-button>
        <el-button
          v-if="isDraft(row)"
          v-permission="'basedata.bom.update'"
          link
          type="primary"
          @click="openForm('edit', row)"
        >
          {{ t('common.action.edit') }}
        </el-button>
        <el-button
          v-if="isDraft(row)"
          v-permission="'basedata.bom.submit'"
          link
          type="primary"
          @click="submit(row)"
        >
          {{ t('action.basedata.bom.submit') }}
        </el-button>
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
        <el-button
          v-if="isActive(row)"
          v-permission="'basedata.bom.deactivate'"
          link
          type="warning"
          @click="deactivate(row)"
        >
          {{ t('action.basedata.bom.deactivate') }}
        </el-button>
        <el-button v-permission="'kernel.audit.view'" link type="primary" @click="openHistory(row)">
          {{ t('ui.kernel.audit.record_title') }}
        </el-button>
        <el-button
          v-if="isDraft(row)"
          v-permission="'basedata.bom.delete'"
          link
          type="danger"
          @click="remove(row)"
        >
          {{ t('common.action.delete') }}
        </el-button>
      </template>
    </SfTable>
    <div v-else v-loading="true" class="bom-list-loading" />
    <BomFormDialog
      v-model:open="formOpen"
      :record-id="editingId"
      :mode="formMode"
      @saved="table?.reload()"
    />
    <BomSubmitDepartmentDialog v-model:open="departmentOpen" @confirm="submitWithDepartment" />
    <BomExpandDrawer v-model:open="expandOpen" :bom-id="expandId" :bom-code="expandCode" />
    <BomWhereUsedDrawer
      v-model:open="whereUsedOpen"
      :material-id="whereUsedMaterial"
      :material-label="whereUsedLabel"
    />
    <RecordChangeDrawer
      v-model:open="historyOpen"
      :object-code="BOM_OBJECT"
      :record-id="historyId"
    />
  </el-card>
</template>

<style scoped>
.bom-list-loading {
  min-height: 200px;
}
</style>
