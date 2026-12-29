<script setup lang="ts">
// 物料（FE-110，F-B03）：基于通用列表骨架 SfListPage，只提供数据源、筛选区、状态动作与表单插槽。
// 页面 key basedata.material.list，菜单路由 /basedata/material；按钮级权限用 v-permission。
import type { FieldOption, RecordData } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { listViewSource } from '@/platform/api/list-views'
import { optionLabel } from '@/platform/schema-form/field-text'
import SfListPage from '@/platform/schema-table/SfListPage.vue'
import SfQueryFilters from '@/platform/schema-table/SfQueryFilters.vue'
import { useQuickQuery } from '@/platform/schema-table/use-quick-query'
import { createActionsCache } from '@/platform/workflow/state-actions'
import SfStatusActions from '@/platform/workflow/SfStatusActions.vue'

import MaterialBatchEditDialog from './MaterialBatchEditDialog.vue'
import MaterialFormDialog from './MaterialFormDialog.vue'
import { MATERIAL_OBJECT, materialListSource } from './material-api'

const { t, te } = useI18n()
const api = useApi()
const { query, exportData } = materialListSource(api)
const quick = useQuickQuery()
const views = listViewSource(api, MATERIAL_OBJECT)
/** 动作按「对象 + 行状态」取并缓存：接口按状态而非按记录返回，缓存 key 与响应天然一致 */
const actionsCache = createActionsCache()

/** 物料属性标签优先用物料自己的简称，其他分组字段用选项显示名 */
const groupLabel = (option: FieldOption) =>
  te(`ui.basedata.material.filter.${option.value}`)
    ? t(`ui.basedata.material.filter.${option.value}`)
    : optionLabel(t, option)
const statusOf = (row: RecordData) => String(row.values.status ?? '')

/**
 * 启用 / 停用（状态机动作，ADR 0092）：确认后以最新版本号调用；列表行不一定带版本号，先取一次详情。
 * 失败（如并发修改、无权限）按错误码提示。
 */
async function runAction(
  row: RecordData,
  action: string,
  reload: () => Promise<void> | undefined,
): Promise<void> {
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
    await reload()
  } catch (error) {
    notifyError(error, t)
  }
}
</script>

<template>
  <SfListPage
    :object-code="MATERIAL_OBJECT"
    permission="basedata.material"
    i18n-prefix="ui.basedata.material"
    :query="(request) => query({ ...request, filters: quick.combine(request.filters) })"
    :export-data="(request) => exportData({ ...request, filters: quick.combine(request.filters) })"
    :on-schema="quick.restore"
    :remove-record="(id) => api.basedata.deleteMaterial(id)"
  >
    <template #filters="filters">
      <SfQueryFilters
        v-bind="filters"
        :views="views"
        :query="query"
        :quick="quick"
        group-field="materialType"
        :group-label="groupLabel"
        :code-lookup-title="t('ui.basedata.material.title')"
      />
    </template>
    <template #rowActions="{ row, reload }">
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
        @run="runAction(row, $event, reload)"
      />
    </template>
    <template #batchEdit="{ ids, close, saved }">
      <MaterialBatchEditDialog :ids="ids" @close="close" @saved="saved" />
    </template>
    <template #form="{ recordId, open, setOpen, saved }">
      <MaterialFormDialog
        :key="recordId ?? 'create'"
        :open="open"
        :record-id="recordId"
        @update:open="setOpen"
        @saved="saved"
      />
    </template>
  </SfListPage>
</template>
