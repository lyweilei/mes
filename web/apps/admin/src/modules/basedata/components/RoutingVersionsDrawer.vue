<script setup lang="ts">
import type { RecordData } from '@mes/shared'
import { ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

import { routingVersionsRequest } from '../pages/routing-api'

/** 版本列表（F-B05）：与所选路线同名的全部版本，标出状态与生效日期；新建版本在列表页的行操作里 */
const props = defineProps<{ name: string | null }>()
const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{ view: [row: RecordData] }>()

const { t } = useI18n()
const api = useApi()

const rows = shallowRef<RecordData[]>([])
const loading = ref(false)
let sequence = 0

async function load(): Promise<void> {
  const current = ++sequence
  rows.value = []
  if (props.name === null) {
    return
  }
  loading.value = true
  try {
    const response = await api.basedata.queryRoutings(routingVersionsRequest(props.name))
    if (current === sequence) {
      rows.value = response.items
    }
  } catch (error) {
    if (current === sequence) {
      notifyError(error, t)
    }
  } finally {
    if (current === sequence) {
      loading.value = false
    }
  }
}

const text = (row: RecordData, key: string): string => String(row.values[key] ?? '')

watch(
  () => [open.value, props.name] as const,
  ([visible]) => {
    if (visible) {
      void load()
    }
  },
  { immediate: true },
)
</script>

<template>
  <el-drawer
    v-model="open"
    :title="t('ui.basedata.routing.versions.title', { name: name ?? '' })"
    size="640px"
    destroy-on-close
  >
    <el-table
      v-loading="loading"
      :data="rows"
      :empty-text="t('ui.basedata.routing.versions.empty')"
    >
      <el-table-column :label="t('field.basedata.routing.version_no')" prop="versionNo" width="100">
        <template #default="{ row }">{{ text(row as RecordData, 'versionNo') }}</template>
      </el-table-column>
      <el-table-column :label="t('field.basedata.routing.code')" min-width="160">
        <template #default="{ row }">{{ text(row as RecordData, 'code') }}</template>
      </el-table-column>
      <el-table-column :label="t('field.basedata.routing.status')" width="100">
        <template #default="{ row }">
          {{ t(`enum.basedata.routing_status.${text(row as RecordData, 'status')}`) }}
        </template>
      </el-table-column>
      <el-table-column :label="t('field.basedata.routing.effective_date')" width="120">
        <template #default="{ row }">{{ text(row as RecordData, 'effectiveDate') }}</template>
      </el-table-column>
      <el-table-column width="80">
        <template #default="{ row }">
          <el-button link type="primary" @click="emit('view', row as RecordData)">
            {{ t('common.action.view') }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>
  </el-drawer>
</template>
