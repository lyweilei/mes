<script setup lang="ts">
import type { ConfigPackageListItemDto } from '@mes/api-client'
import { ElMessage } from 'element-plus'
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import ConfigPackageDetailDrawer from './ConfigPackageDetailDrawer.vue'
import ConfigPackageExportDialog from './ConfigPackageExportDialog.vue'
import { formatDateTime } from './config-package-display'

const { t } = useI18n()
const api = useApi()

const items = ref<ConfigPackageListItemDto[]>([])
const templatesOnly = ref(false)
const loading = ref(false)
const loadFailed = ref(false)

const exportVisible = ref(false)
const detailVisible = ref(false)
const detailId = ref<string | null>(null)

/** 请求序号：连续切换筛选时只采用最新一次的结果 */
let latestRequest = 0

async function load(): Promise<void> {
  const request = ++latestRequest
  loading.value = true
  loadFailed.value = false
  try {
    const result = await api.tenants.listConfigPackages(templatesOnly.value || undefined)
    if (request === latestRequest) {
      items.value = result
    }
  } catch (error) {
    if (request === latestRequest) {
      loadFailed.value = true
      ElMessage.error(errorText(error, t))
    }
  } finally {
    if (request === latestRequest) {
      loading.value = false
    }
  }
}

function openDetail(id: string): void {
  detailId.value = id
  detailVisible.value = true
}

async function onExported(id: string, current: boolean): Promise<void> {
  ElMessage.success(t('ui.ops.config_package.exported_done'))
  await load()
  if (current) {
    openDetail(id)
  }
}

onMounted(load)
</script>

<template>
  <el-card shadow="never">
    <template #header>
      <div class="config-page__header">
        <span class="config-page__title">{{ t('ui.ops.config_package.title') }}</span>
        <el-button class="config-page__export" type="primary" @click="exportVisible = true">
          {{ t('ui.ops.config_package.action.export') }}
        </el-button>
      </div>
    </template>

    <el-checkbox v-model="templatesOnly" class="config-page__templates" @change="load">
      {{ t('ui.ops.config_package.filter.templates_only') }}
    </el-checkbox>

    <el-table v-loading="loading" :data="items" :empty-text="t('common.state.empty')">
      <el-table-column :label="t('ui.ops.config_package.field.code')" min-width="140" prop="code" />
      <el-table-column :label="t('ui.ops.config_package.field.name')" min-width="180" prop="name" />
      <el-table-column
        :label="t('ui.ops.config_package.column.latest_version')"
        width="100"
        prop="latestVersion"
      />
      <el-table-column :label="t('ui.ops.config_package.field.template')" width="130">
        <template #default="{ row }">
          <el-tag v-if="row.publishedVersion !== null" type="success" size="small">
            {{ t('ui.ops.config_package.template_version', { version: row.publishedVersion }) }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column :label="t('ui.ops.config_package.column.updated_at')" min-width="150">
        <template #default="{ row }">{{ formatDateTime(row.updatedAt) }}</template>
      </el-table-column>
      <el-table-column :label="t('common.label.actions')" width="100" fixed="right">
        <template #default="{ row }">
          <el-button class="config-page__detail" link type="primary" @click="openDetail(row.id)">
            {{ t('common.action.view') }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>

    <div v-if="loadFailed" class="config-page__retry">
      <el-button link type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
    </div>

    <ConfigPackageExportDialog v-model="exportVisible" @done="onExported" />
    <ConfigPackageDetailDrawer v-model="detailVisible" :package-id="detailId" @changed="load" />
  </el-card>
</template>

<style scoped>
.config-page__header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.config-page__title {
  font-size: var(--el-font-size-large);
  font-weight: 600;
}

.config-page__templates {
  margin-bottom: 12px;
}

.config-page__retry {
  margin-top: 12px;
  text-align: center;
}
</style>
