<script setup lang="ts">
import type { TenantUsageDto } from '@mes/api-client'
import { ElMessage } from 'element-plus'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import { barPercents, formatBytes, lastDaysRange } from './usage-display'

const props = defineProps<{ tenantId: string | null; tenantName: string }>()
const visible = defineModel<boolean>({ required: true })

const { t } = useI18n()
const api = useApi()

const range = ref<[string, string]>(lastDaysRange(new Date()))
const usage = ref<TenantUsageDto | null>(null)
const loading = ref(false)
const loadFailed = ref(false)

/** 请求序号：连续切换区间 / 租户时只采用最新一次的结果 */
let latestRequest = 0

async function load(): Promise<void> {
  if (!props.tenantId) {
    return
  }
  const request = ++latestRequest
  loading.value = true
  loadFailed.value = false
  try {
    const result = await api.tenants.getTenantUsage(props.tenantId, range.value[0], range.value[1])
    if (request === latestRequest) {
      usage.value = result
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

function onRangeChange(value: [string, string] | null): void {
  // 清空区间时回到默认最近 30 天
  range.value = value ?? lastDaysRange(new Date())
  void load()
}

watch(
  () => [visible.value, props.tenantId] as const,
  ([open]) => {
    if (open) {
      usage.value = null
      range.value = lastDaysRange(new Date())
      void load()
    }
  },
)

const days = computed(() => usage.value?.days ?? [])
const smsBars = computed(() => barPercents(days.value.map((d) => d.smsCount)))
const storageBars = computed(() => barPercents(days.value.map((d) => d.storageBytes)))
</script>

<template>
  <el-drawer
    v-model="visible"
    size="640px"
    :title="t('ui.ops.usage.trend_title', { name: tenantName })"
  >
    <el-date-picker
      class="usage-trend__range"
      type="daterange"
      value-format="YYYY-MM-DD"
      :model-value="range"
      :clearable="false"
      @update:model-value="onRangeChange"
    />

    <div v-loading="loading">
      <p class="usage-trend__total">
        {{ t('ui.ops.usage.sms_total', { count: usage?.smsTotal ?? 0 }) }}
      </p>

      <el-empty v-if="!loading && days.length === 0" :description="t('common.state.empty')" />
      <template v-else>
        <h4 class="usage-trend__heading">{{ t('ui.ops.usage.chart.sms') }}</h4>
        <div class="usage-trend__chart" role="img" :aria-label="t('ui.ops.usage.chart.sms')">
          <div
            v-for="(day, i) in days"
            :key="day.date"
            class="usage-trend__bar usage-trend__bar--sms"
            :title="`${day.date}: ${day.smsCount}`"
            :style="{ height: `${smsBars[i]}%` }"
          />
        </div>
        <h4 class="usage-trend__heading">{{ t('ui.ops.usage.chart.storage') }}</h4>
        <div class="usage-trend__chart" role="img" :aria-label="t('ui.ops.usage.chart.storage')">
          <div
            v-for="(day, i) in days"
            :key="day.date"
            class="usage-trend__bar usage-trend__bar--storage"
            :title="`${day.date}: ${formatBytes(day.storageBytes)}`"
            :style="{ height: `${storageBars[i]}%` }"
          />
        </div>

        <el-table class="usage-trend__table" :data="[...days].reverse()" max-height="360">
          <el-table-column :label="t('ui.ops.usage.column.date')" prop="date" min-width="120" />
          <el-table-column :label="t('ui.ops.usage.column.sms')" prop="smsCount" min-width="100" />
          <el-table-column :label="t('ui.ops.usage.column.storage')" min-width="120">
            <template #default="{ row }">{{ formatBytes(row.storageBytes) }}</template>
          </el-table-column>
          <el-table-column
            :label="t('ui.ops.usage.column.attachments')"
            prop="attachmentCount"
            min-width="100"
          />
        </el-table>
      </template>

      <div v-if="loadFailed" class="usage-trend__retry">
        <el-button link type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
      </div>
    </div>
  </el-drawer>
</template>

<style scoped>
.usage-trend__range {
  margin-bottom: 12px;
}

.usage-trend__total {
  margin: 0 0 8px;
  color: var(--el-text-color-regular);
}

.usage-trend__heading {
  margin: 12px 0 6px;
  font-size: var(--el-font-size-base);
  color: var(--el-text-color-primary);
}

.usage-trend__chart {
  display: flex;
  align-items: flex-end;
  gap: 2px;
  height: 90px;
  padding: 4px;
  border-bottom: 1px solid var(--el-border-color-light);
}

.usage-trend__bar {
  flex: 1;
  min-height: 1px;
  border-radius: 2px 2px 0 0;
}

.usage-trend__bar--sms {
  background-color: var(--el-color-primary);
}

.usage-trend__bar--storage {
  background-color: var(--el-color-success);
}

.usage-trend__table {
  margin-top: 16px;
}

.usage-trend__retry {
  margin-top: 12px;
  text-align: center;
}
</style>
