<script setup lang="ts">
// 全局操作日志查询（FE-106，F-K10）：按分类 / 动作 / 对象 / 操作人 / 时间 / 关键字筛选，分页，
// 展开一行看字段变化。日志只读、不可删除；操作人姓名与字段显示名在前端解析（ADR 0033 #7）。
import type { AuditLogDto } from '@mes/api-client'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { queryUserOptions, type UserOption } from '@/platform/api/users'
import { actionKey, categoryKey, formatTime } from '@/platform/audit/audit-format'
import AuditChanges from '@/platform/audit/AuditChanges.vue'
import { useFieldLabels } from '@/platform/audit/useFieldLabels'
import { useUserNames } from '@/platform/audit/useUserNames'

const PAGE_SIZE = 20
const CATEGORIES = ['data', 'auth', 'permission', 'config', 'import_export'] as const
const ACTIONS = ['create', 'update', 'delete', 'login', 'export', 'import'] as const

const { t, te } = useI18n()
const api = useApi()
const userNames = useUserNames()
const labels = useFieldLabels()

const items = shallowRef<AuditLogDto[]>([])
const total = ref(0)
const page = ref(1)
const loading = ref(false)
const failed = ref(false)
const objectCodes = shallowRef<string[]>([])
const operatorOptions = shallowRef<UserOption[]>([])

const category = ref('')
const initialQuery = useRoute()?.query
const action = ref(initialQuery?.action === 'import' ? 'import' : '')
const objectCode = ref(typeof initialQuery?.objectCode === 'string' ? initialQuery.objectCode : '')
const userId = ref('')
const range = ref<[Date, Date] | null>(null)
const keyword = ref('')

const objectLabel = (code: string | null | undefined): string =>
  !code ? '' : te(`object.${code}`) ? t(`object.${code}`) : code
const operator = (log: AuditLogDto): string =>
  (log.userId ? userNames.names.get(log.userId) : '') ||
  (log.userId ? t('ui.kernel.audit.unknown_user') : '')
const asLog = (row: unknown): AuditLogDto => row as AuditLogDto
const hasRange = computed(() => range.value !== null)

/** 只采用最后一次加载的结果 */
let sequence = 0

async function load(): Promise<void> {
  const current = ++sequence
  loading.value = true
  failed.value = false
  try {
    const result = await api.kernel.searchAuditLogs(
      category.value || undefined,
      action.value || undefined,
      objectCode.value || undefined,
      userId.value || undefined,
      hasRange.value ? range.value![0].toISOString() : undefined,
      hasRange.value ? range.value![1].toISOString() : undefined,
      keyword.value.trim() || undefined,
      page.value,
      PAGE_SIZE,
    )
    await Promise.all([
      userNames.resolve(result.items.map((i) => i.userId)),
      labels.load(result.items.map((i) => i.objectCode)),
    ])
    if (current === sequence) {
      items.value = result.items
      total.value = result.total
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

function search(): void {
  page.value = 1
  void load()
}

function reset(): void {
  category.value = ''
  action.value = ''
  objectCode.value = ''
  userId.value = ''
  range.value = null
  keyword.value = ''
  search()
}

async function searchOperators(keywordText: string): Promise<void> {
  try {
    operatorOptions.value = await queryUserOptions(api, { keyword: keywordText, maxItems: 20 })
  } catch {
    operatorOptions.value = []
  }
}

async function init(): Promise<void> {
  // 对象与操作人只是筛选项，取不到不影响查询
  const [objects] = await Promise.allSettled([
    api.kernel.listBusinessObjects(),
    searchOperators(''),
  ])
  if (objects.status === 'fulfilled') {
    objectCodes.value = objects.value.map((o) => o.code)
  }
  await load()
}

void init()
</script>

<template>
  <el-card role="region" :aria-label="t('ui.kernel.audit.title')">
    <el-form inline class="audit-page__filters" @submit.prevent="search">
      <el-form-item :label="t('ui.kernel.audit.column.category')">
        <el-select v-model="category" clearable class="audit-page__select">
          <el-option v-for="c in CATEGORIES" :key="c" :value="c" :label="t(categoryKey(c))" />
        </el-select>
      </el-form-item>
      <el-form-item :label="t('ui.kernel.audit.column.action')">
        <el-select v-model="action" clearable class="audit-page__select">
          <el-option v-for="a in ACTIONS" :key="a" :value="a" :label="t(actionKey(a))" />
        </el-select>
      </el-form-item>
      <el-form-item :label="t('ui.kernel.audit.column.object')">
        <el-select v-model="objectCode" clearable filterable class="audit-page__select">
          <el-option v-for="o in objectCodes" :key="o" :value="o" :label="objectLabel(o)" />
        </el-select>
      </el-form-item>
      <el-form-item :label="t('ui.kernel.audit.column.operator')">
        <el-select
          v-model="userId"
          clearable
          filterable
          remote
          :remote-method="searchOperators"
          class="audit-page__select"
        >
          <el-option v-for="u in operatorOptions" :key="u.id" :value="u.id" :label="u.name" />
        </el-select>
      </el-form-item>
      <el-form-item :label="t('ui.kernel.audit.column.time')">
        <el-date-picker v-model="range" type="datetimerange" :clearable="true" />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.audit.keyword')">
        <el-input v-model="keyword" class="audit-page__keyword" clearable @keyup.enter="search" />
      </el-form-item>
      <el-form-item>
        <el-button type="primary" @click="search">{{ t('common.action.search') }}</el-button>
        <el-button @click="reset">{{ t('common.action.reset') }}</el-button>
      </el-form-item>
    </el-form>
    <el-result v-if="failed" icon="error" :title="t('ui.kernel.audit.load_failed')">
      <template #extra>
        <el-button type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <template v-else>
      <el-table
        v-loading="loading"
        :data="items"
        row-key="id"
        :empty-text="t('ui.kernel.audit.empty')"
      >
        <el-table-column type="expand">
          <template #default="{ row }">
            <AuditChanges
              v-if="asLog(row).changes.length > 0"
              :changes="asLog(row).changes"
              :label="(key: string) => labels.label(asLog(row).objectCode, key)"
            />
            <span v-else>{{ asLog(row).detail ?? t('ui.kernel.audit.no_changes') }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.audit.column.time')" width="180">
          <template #default="{ row }">{{ formatTime(asLog(row).occurredAt) }}</template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.audit.column.operator')" width="140">
          <template #default="{ row }">{{ operator(asLog(row)) }}</template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.audit.column.category')" width="120">
          <template #default="{ row }">{{ t(categoryKey(asLog(row).category)) }}</template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.audit.column.action')" width="100">
          <template #default="{ row }">{{ t(actionKey(asLog(row).action)) }}</template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.audit.column.object')" min-width="140">
          <template #default="{ row }">{{ objectLabel(asLog(row).objectCode) }}</template>
        </el-table-column>
        <el-table-column
          :label="t('ui.kernel.audit.column.record')"
          prop="recordLabel"
          min-width="160"
        />
      </el-table>
      <el-pagination
        v-model:current-page="page"
        class="audit-page__pager"
        :page-size="PAGE_SIZE"
        :total="total"
        layout="total, prev, pager, next"
        @current-change="load"
      />
    </template>
  </el-card>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.audit-page__select {
  @apply tw:w-[160px];
}

.audit-page__pager {
  @apply tw:justify-end tw:mt-ui-md;
}
</style>
