<script setup lang="ts">
// 通用记录列表页（增强表格版）：由 RecordPageConfig 驱动，基于 SfListPage 骨架 + SfQueryFilters 筛选区 + 通用记录表单。
// 文案键前缀 ui.<objectCode>：.title .schema_failed .create .delete_confirm .dialog.{create,edit} .batch.*
import { useTemplateRef } from 'vue'

import { useApi } from '@/platform/api/api-clients'
import { listViewSource } from '@/platform/api/list-views'
import SfListPage from '@/platform/schema-table/SfListPage.vue'
import SfQueryFilters from '@/platform/schema-table/SfQueryFilters.vue'
import { useQuickQuery } from '@/platform/schema-table/use-quick-query'

import RecordFormDialog from './RecordFormDialog.vue'
import type { RecordPageConfig } from './types'

const props = withDefaults(
  defineProps<{
    config: RecordPageConfig
    createDisabled?: boolean
    importable?: boolean
    collapseActions?: boolean
  }>(),
  { createDisabled: false, importable: false, collapseActions: false },
)
const emit = defineEmits<{ saved: []; imported: [] }>()
const list = useTemplateRef<InstanceType<typeof SfListPage>>('list')
defineExpose({ reload: () => list.value?.reload() })

const api = useApi()
const source = props.config.source(api)
const views = listViewSource(api, props.config.objectCode)
const quick = useQuickQuery()
const textPrefix = `ui.${props.config.objectCode}`
</script>

<template>
  <SfListPage
    ref="list"
    :object-code="config.objectCode"
    :permission="config.permission"
    :i18n-prefix="textPrefix"
    :query="(request) => source.query({ ...request, filters: quick.combine(request.filters) })"
    :export-data="
      (request) => source.exportData?.({ ...request, filters: quick.combine(request.filters) })
    "
    :on-schema="quick.restore"
    :remove-record="source.remove"
    :record-code="(row) => String(row.values[config.labelField ?? 'code'] ?? '')"
    :importable="importable"
    :create-disabled="createDisabled"
    :collapse-actions="collapseActions"
    :printable="false"
    @saved="emit('saved')"
    @imported="emit('imported')"
  >
    <template #filters="filters">
      <SfQueryFilters v-bind="filters" :views="views" :query="source.query" :quick="quick" />
    </template>
    <template #toolbar><slot name="toolbar" /></template>
    <template v-if="$slots.notice" #notice><slot name="notice" /></template>
    <template #rowActions="{ row, reload }"
      ><slot name="rowActions" :row="row" :reload="reload"
    /></template>
    <template #form="{ recordId, open, setOpen, saved }">
      <RecordFormDialog
        :open="open"
        :object-code="config.objectCode"
        :text-prefix="textPrefix"
        :source="source"
        :record-id="recordId"
        @update:open="setOpen"
        @saved="saved"
      />
    </template>
  </SfListPage>
</template>
