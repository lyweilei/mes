<script setup lang="ts">
import type { TenantUsageOverviewItemDto } from '@mes/api-client'
import { ElMessage } from 'element-plus'
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import UsageTrendDrawer from './UsageTrendDrawer.vue'
import { formatBytes } from './usage-display'

const { t } = useI18n()
const api = useApi()

/** 所选月份：该月 1 日；缺省当月 */
const month = ref<Date>(new Date())
const items = ref<TenantUsageOverviewItemDto[]>([])
const loading = ref(false)
const loadFailed = ref(false)

const drawerVisible = ref(false)
const drawerTenant = ref<TenantUsageOverviewItemDto | null>(null)

/** 请求序号：连续切换月份时只采用最新一次的结果 */
let latestRequest = 0

async function load(): Promise<void> {
  const request = ++latestRequest
  loading.value = true
  loadFailed.value = false
  try {
    const result = await api.tenants.getTenantUsageOverview(
      month.value.getFullYear(),
      month.value.getMonth() + 1,
    )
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

function onMonthChange(value: Date | null): void {
  if (value) {
    month.value = value
    void load()
  }
}

function openTrend(row: TenantUsageOverviewItemDto): void {
  drawerTenant.value = row
  drawerVisible.value = true
}

onMounted(load)
</script>

<template>
  <el-card shadow="never">
    <template #header>
      <span class="usage-page__title">{{ t('ui.ops.usage.title') }}</span>
    </template>

    <el-date-picker
      class="usage-page__month"
      type="month"
      :model-value="month"
      :clearable="false"
      @update:model-value="onMonthChange"
    />
    <p class="usage-page__hint">{{ t('ui.ops.usage.hint') }}</p>

    <el-table v-loading="loading" :data="items" :empty-text="t('common.state.empty')">
      <el-table-column :label="t('ui.ops.usage.column.tenant')" prop="tenantName" min-width="180" />
      <el-table-column :label="t('ui.ops.usage.column.sms')" prop="smsCount" width="120" />
      <el-table-column :label="t('ui.ops.usage.column.storage')" width="140">
        <template #default="{ row }">{{ formatBytes(row.storageBytes) }}</template>
      </el-table-column>
      <el-table-column
        :label="t('ui.ops.usage.column.attachments')"
        prop="attachmentCount"
        width="120"
      />
      <el-table-column :label="t('common.label.actions')" width="120" fixed="right">
        <template #default="{ row }">
          <el-button
            class="usage-page__trend"
            link
            type="primary"
            @click="openTrend(row as TenantUsageOverviewItemDto)"
          >
            {{ t('ui.ops.usage.action.trend') }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>

    <div v-if="loadFailed" class="usage-page__retry">
      <el-button link type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
    </div>

    <UsageTrendDrawer
      v-model="drawerVisible"
      :tenant-id="drawerTenant?.tenantId ?? null"
      :tenant-name="drawerTenant?.tenantName ?? ''"
    />
  </el-card>
</template>

<style scoped>
.usage-page__title {
  font-size: var(--el-font-size-large);
  font-weight: 600;
}

.usage-page__month {
  margin-bottom: 8px;
}

.usage-page__hint {
  margin: 0 0 12px;
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}

.usage-page__retry {
  margin-top: 12px;
  text-align: center;
}
</style>
