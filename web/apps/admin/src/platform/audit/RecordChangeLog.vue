<script setup lang="ts">
import type { AuditLogDto } from '@mes/api-client'
import { ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

import AuditChanges from './AuditChanges.vue'
import { actionKey, formatTime } from './audit-format'
import { useFieldLabels } from './useFieldLabels'
import { useChangeValues } from './useChangeValues'
import { useUserNames } from './useUserNames'

const PAGE_SIZE = 20

/**
 * 单据详情的「变更记录」（F-K10）：某条记录的新增 / 修改 / 删除历史，新的在前，每条显示操作人、时间与字段变化。
 * 日志只读；字段显示名按对象字段清单解析，操作人由用户 ID 解析姓名。
 */
const props = defineProps<{ objectCode: string; recordId: string; hideCreate?: boolean }>()

const { t } = useI18n()
const api = useApi()
const userNames = useUserNames()
const labels = useFieldLabels()
const values = useChangeValues(labels.definition)

const items = shallowRef<AuditLogDto[]>([])
const total = ref(0)
const page = ref(1)
const loading = ref(false)
const failed = ref(false)

/** 只采用最后一次加载的结果（切换记录时旧响应可能后到） */
let sequence = 0

async function load(): Promise<void> {
  const current = ++sequence
  loading.value = true
  failed.value = false
  try {
    const result = await api.kernel.getRecordAuditLogs(
      props.objectCode,
      props.recordId,
      page.value,
      PAGE_SIZE,
    )
    if (current !== sequence) return
    const visible = props.hideCreate
      ? result.items.filter((item) => item.action !== 'create')
      : result.items
    let count = result.total - (result.items.length - visible.length)
    // 仅当最后一页可能只含创建事件时核对末条，避免空白尾页。
    if (
      props.hideCreate &&
      page.value * PAGE_SIZE < result.total &&
      result.total % PAGE_SIZE === 1
    ) {
      const oldest = await api.kernel.getRecordAuditLogs(
        props.objectCode,
        props.recordId,
        Math.ceil(result.total / PAGE_SIZE),
        PAGE_SIZE,
      )
      if (oldest.items[0]?.action === 'create') count--
    }
    await Promise.all([
      userNames.resolve(visible.map((i) => i.userId)),
      labels
        .load([props.objectCode])
        .then(() => (current === sequence ? values.load(props.objectCode, visible) : undefined)),
    ])
    if (current === sequence) {
      items.value = visible
      total.value = count
    }
  } catch (error) {
    if (current === sequence) {
      failed.value = true
      notifyError(error, t)
    }
  } finally {
    if (current === sequence) {
      loading.value = false
    }
  }
}

const operator = (log: AuditLogDto): string =>
  (log.userId ? userNames.names.get(log.userId) : '') || t('ui.kernel.audit.unknown_user')

watch(
  () => [props.objectCode, props.recordId, props.hideCreate],
  () => {
    page.value = 1
    void load()
  },
  { immediate: true },
)
</script>

<template>
  <div v-loading="loading" class="record-change-log">
    <el-result v-if="failed" icon="error" :title="t('ui.kernel.audit.load_failed')">
      <template #extra>
        <el-button type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <el-empty
      v-else-if="!loading && items.length === 0"
      :description="t('ui.kernel.audit.empty')"
    />
    <el-timeline v-else>
      <el-timeline-item
        v-for="log in items"
        :key="log.id"
        :timestamp="formatTime(log.occurredAt)"
        placement="top"
      >
        <div class="record-change-log__head tw:flex tw:gap-ui-sm tw:items-center tw:mb-ui-xs">
          <strong>{{ operator(log) }}</strong>
          <el-tag size="small">{{ t(actionKey(log.action)) }}</el-tag>
        </div>
        <AuditChanges
          :changes="values.changes(log.objectCode ?? objectCode, log.changes)"
          :label="(key: string) => labels.label(log.objectCode ?? objectCode, key)"
        />
      </el-timeline-item>
    </el-timeline>
    <el-pagination
      v-if="total > PAGE_SIZE"
      v-model:current-page="page"
      :page-size="PAGE_SIZE"
      :total="total"
      layout="prev, pager, next"
      @current-change="load"
    />
  </div>
</template>
