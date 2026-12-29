<script setup lang="ts">
// 仅开发环境：用契约样例开发与演示 Schema 表格（FE-006；BE-010 完成后改为联调真实接口）
import listSample from '@contracts/material.list.json'
import type { ExportRequest, ListQueryRequest, ListSchema } from '@mes/shared'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import SfTable from '@/platform/schema-table/SfTable.vue'
import type { ExportResult } from '@/platform/schema-table/types'

import { mockLookup, mockQuery } from './list-mock'

const { t } = useI18n()

const schema = listSample as unknown as ListSchema
/** 模拟超过同步导出行数：后端返回 202 与任务号 */
const asyncExport = ref(false)
const lastRequest = ref<ListQueryRequest | ExportRequest | null>(null)
const payload = computed(() => JSON.stringify(lastRequest.value, null, 2))

function query(request: ListQueryRequest) {
  lastRequest.value = request
  return mockQuery(request)
}

async function exportData(request: ExportRequest): Promise<ExportResult> {
  lastRequest.value = request
  return asyncExport.value ? { taskId: 'demo-task' } : undefined
}
</script>

<template>
  <el-card role="region" :aria-label="t('ui.kernel.schema_table_demo.title')">
    <SfTable :schema="schema" :query="query" :export-data="exportData" :lookup="mockLookup">
      <template #toolbar>
        <el-checkbox v-model="asyncExport" :label="t('ui.kernel.schema_table_demo.async_export')" />
      </template>
    </SfTable>
    <el-divider content-position="left">{{ t('ui.kernel.schema_table_demo.payload') }}</el-divider>
    <pre class="demo-payload">{{ payload }}</pre>
  </el-card>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.demo-payload {
  @apply tw:m-0 tw:text-ui-xs tw:text-body;
}
</style>
