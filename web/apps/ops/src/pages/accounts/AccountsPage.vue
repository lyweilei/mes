<script setup lang="ts">
import type { OperatorAccountDto } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'
import { useShellStore } from '@/platform/shell.store'

import AccountCreateDialog from './AccountCreateDialog.vue'
import { formatDateTime, maskPhone } from './account-display'

const PAGE_SIZE = 20

const { t } = useI18n()
const api = useApi()
const shell = useShellStore()

const items = ref<OperatorAccountDto[]>([])
const total = ref(0)
const page = ref(1)
const loading = ref(false)
const loadFailed = ref(false)
const createVisible = ref(false)
const busyId = ref<string | null>(null)

/** 请求序号：连续翻页时只采用最新一次请求的结果，较早发出的请求后返回也不覆盖 */
let latestRequest = 0

async function load(): Promise<void> {
  const request = ++latestRequest
  loading.value = true
  loadFailed.value = false
  try {
    const result = await api.accounts.listOperatorAccounts(page.value, PAGE_SIZE)
    if (request !== latestRequest) {
      return
    }
    items.value = result.items
    total.value = result.total
  } catch (error) {
    if (request !== latestRequest) {
      return
    }
    loadFailed.value = true
    ElMessage.error(errorText(error, t))
  } finally {
    if (request === latestRequest) {
      loading.value = false
    }
  }
}

async function changePage(next: number): Promise<void> {
  page.value = next
  await load()
}

async function onCreated(): Promise<void> {
  ElMessage.success(t('ui.ops.account.created'))
  page.value = 1
  await load()
}

/** 表格插槽里的行是宽泛的记录类型，这里收窄回账号 */
function asAccount(row: unknown): OperatorAccountDto {
  return row as OperatorAccountDto
}

async function toggle(account: OperatorAccountDto): Promise<void> {
  if (busyId.value !== null) {
    return
  }
  if (account.isEnabled) {
    // 停用会让对方的全部会话立即失效，需要二次确认
    try {
      await ElMessageBox.confirm(
        t('ui.ops.account.confirm_disable', { name: account.name }),
        t('ui.ops.account.action.disable'),
        { type: 'warning' },
      )
    } catch {
      return
    }
  }
  busyId.value = account.id
  try {
    const updated = account.isEnabled
      ? await api.accounts.disableOperatorAccount(account.id)
      : await api.accounts.enableOperatorAccount(account.id)
    items.value = items.value.map((a) => (a.id === updated.id ? updated : a))
    ElMessage.success(
      t(updated.isEnabled ? 'ui.ops.account.enabled_done' : 'ui.ops.account.disabled_done'),
    )
  } catch (error) {
    ElMessage.error(errorText(error, t))
  } finally {
    busyId.value = null
  }
}

onMounted(load)
</script>

<template>
  <el-card shadow="never">
    <template #header>
      <div class="accounts-page__header">
        <span class="accounts-page__title">{{ t('ui.ops.account.title') }}</span>
        <el-button class="accounts-page__create" type="primary" @click="createVisible = true">
          {{ t('common.action.create') }}
        </el-button>
      </div>
    </template>

    <el-table v-loading="loading" :data="items" :empty-text="t('common.state.empty')">
      <el-table-column :label="t('ui.ops.account.column.name')" min-width="140">
        <template #default="{ row }">
          {{ row.name }}
          <el-tag v-if="row.id === shell.operator?.id" size="small" type="info">
            {{ t('ui.ops.account.self') }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column :label="t('ui.ops.account.column.phone')" min-width="140">
        <template #default="{ row }">
          {{ maskPhone(row.phone) }}
        </template>
      </el-table-column>
      <el-table-column :label="t('ui.ops.account.column.role')" min-width="120">
        <template #default="{ row }">
          {{ t(`ui.ops.account.role.${row.role}`) }}
        </template>
      </el-table-column>
      <el-table-column :label="t('ui.ops.account.column.status')" width="100">
        <template #default="{ row }">
          <el-tag :type="row.isEnabled ? 'success' : 'info'" size="small">
            {{
              t(row.isEnabled ? 'ui.ops.account.status.enabled' : 'ui.ops.account.status.disabled')
            }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column :label="t('ui.ops.account.column.created_at')" min-width="160">
        <template #default="{ row }">
          {{ formatDateTime(row.createdAt) }}
        </template>
      </el-table-column>
      <el-table-column :label="t('common.label.actions')" width="120" fixed="right">
        <template #default="{ row }">
          <!-- 不能停用自己（后端同样拒绝），不提供入口 -->
          <el-button
            v-if="row.id !== shell.operator?.id"
            class="accounts-page__toggle"
            link
            :type="row.isEnabled ? 'danger' : 'primary'"
            :loading="busyId === row.id"
            @click="toggle(asAccount(row))"
          >
            {{
              t(row.isEnabled ? 'ui.ops.account.action.disable' : 'ui.ops.account.action.enable')
            }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>

    <div v-if="loadFailed" class="accounts-page__retry">
      <el-button link type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
    </div>
    <el-pagination
      v-if="total > PAGE_SIZE"
      class="accounts-page__pager"
      background
      layout="total, prev, pager, next"
      :total="total"
      :page-size="PAGE_SIZE"
      :current-page="page"
      @current-change="changePage"
    />
    <AccountCreateDialog v-model="createVisible" @created="onCreated" />
  </el-card>
</template>

<style scoped>
.accounts-page__header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.accounts-page__title {
  font-size: var(--el-font-size-large);
  font-weight: 600;
}

.accounts-page__retry {
  margin-top: 12px;
  text-align: center;
}

.accounts-page__pager {
  justify-content: flex-end;
  margin-top: 16px;
}
</style>
