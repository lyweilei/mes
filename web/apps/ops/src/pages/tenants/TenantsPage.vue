<script setup lang="ts">
import type { TenantListItemDto } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import TenantCreateDialog from './TenantCreateDialog.vue'
import TenantDetailDrawer from './TenantDetailDrawer.vue'
import TenantExtendDialog from './TenantExtendDialog.vue'
import {
  formatDateTime,
  moduleLabel,
  phaseTagType,
  tenantPhase,
  type TenantPhase,
} from './tenant-display'

const PAGE_SIZE = 20

const { t, te } = useI18n()
const api = useApi()

const items = ref<TenantListItemDto[]>([])
const total = ref(0)
const page = ref(1)
const keyword = ref('')
const status = ref('')
const loading = ref(false)
const loadFailed = ref(false)
const busyId = ref<string | null>(null)

const createVisible = ref(false)
const extendVisible = ref(false)
const extendTarget = ref<TenantListItemDto | null>(null)
const detailVisible = ref(false)
const detailId = ref<string | null>(null)

/** 请求序号：连续查询 / 翻页时只采用最新一次的结果 */
let latestRequest = 0

async function load(): Promise<void> {
  const request = ++latestRequest
  loading.value = true
  loadFailed.value = false
  try {
    const result = await api.tenants.listTenants(
      keyword.value.trim() || undefined,
      status.value || undefined,
      page.value,
      PAGE_SIZE,
    )
    if (request !== latestRequest) {
      return
    }
    // 当前页超出新的最后一页（如删光末页最后一行）：回到最后一页重取
    const lastPage = Math.max(1, Math.ceil(result.total / PAGE_SIZE))
    if (result.items.length === 0 && page.value > lastPage) {
      page.value = lastPage
      loading.value = false
      await load()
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

async function search(): Promise<void> {
  page.value = 1
  await load()
}

async function reset(): Promise<void> {
  keyword.value = ''
  status.value = ''
  await search()
}

async function changePage(next: number): Promise<void> {
  page.value = next
  await load()
}

async function onCreated(): Promise<void> {
  ElMessage.success(t('ui.ops.tenant.created'))
  await search()
}

async function onExtended(): Promise<void> {
  ElMessage.success(t('ui.ops.tenant.extended_done'))
  await load()
}

const asTenant = (row: unknown): TenantListItemDto => row as TenantListItemDto

function phaseOf(tenant: TenantListItemDto): TenantPhase {
  return tenantPhase(tenant, new Date())
}

function openDetail(tenant: TenantListItemDto): void {
  detailId.value = tenant.id
  detailVisible.value = true
}

function openExtend(tenant: TenantListItemDto): void {
  extendTarget.value = tenant
  extendVisible.value = true
}

async function toggle(tenant: TenantListItemDto): Promise<void> {
  if (busyId.value !== null) {
    return
  }
  const disabling = tenant.status === 'active'
  if (disabling) {
    // 停用让该租户全部用户立即无法使用，需二次确认
    try {
      await ElMessageBox.confirm(
        t('ui.ops.tenant.confirm_disable', { name: tenant.name }),
        t('ui.ops.tenant.action.disable'),
        { type: 'warning' },
      )
    } catch {
      return
    }
  }
  busyId.value = tenant.id
  try {
    await (disabling ? api.tenants.disableTenant(tenant.id) : api.tenants.enableTenant(tenant.id))
    ElMessage.success(t(disabling ? 'ui.ops.tenant.disabled_done' : 'ui.ops.tenant.enabled_done'))
    await load()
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
      <div class="tenants-page__header">
        <span class="tenants-page__title">{{ t('ui.ops.tenant.title') }}</span>
        <el-button class="tenants-page__create" type="primary" @click="createVisible = true">
          {{ t('ui.ops.tenant.action.provision') }}
        </el-button>
      </div>
    </template>

    <el-form inline class="tenants-page__filter" @submit.prevent="search">
      <el-form-item>
        <el-input
          v-model="keyword"
          class="tenants-page__keyword"
          clearable
          :placeholder="t('ui.ops.tenant.filter.keyword')"
        />
      </el-form-item>
      <el-form-item>
        <el-select
          v-model="status"
          class="tenants-page__status"
          clearable
          :placeholder="t('ui.ops.tenant.column.status')"
        >
          <el-option :label="t('ui.ops.tenant.status.active')" value="active" />
          <el-option :label="t('ui.ops.tenant.status.disabled')" value="disabled" />
        </el-select>
      </el-form-item>
      <el-form-item>
        <el-button class="tenants-page__search" type="primary" native-type="submit">
          {{ t('common.action.search') }}
        </el-button>
        <el-button @click="reset">{{ t('common.action.reset') }}</el-button>
      </el-form-item>
    </el-form>

    <el-table v-loading="loading" :data="items" :empty-text="t('common.state.empty')">
      <el-table-column
        :label="t('ui.ops.tenant.column.factory_code')"
        min-width="120"
        prop="factoryCode"
      />
      <el-table-column
        :label="t('ui.ops.tenant.column.factory_name')"
        min-width="160"
        prop="factoryName"
      />
      <el-table-column :label="t('ui.ops.tenant.column.name')" min-width="180" prop="name" />
      <el-table-column
        :label="t('ui.ops.tenant.column.admin_phone')"
        min-width="130"
        prop="adminPhone"
      />
      <el-table-column :label="t('ui.ops.tenant.column.kind')" width="90">
        <template #default="{ row }">{{ t(`ui.ops.tenant.kind.${row.kind}`) }}</template>
      </el-table-column>
      <el-table-column :label="t('ui.ops.tenant.column.modules')" min-width="160">
        <template #default="{ row }">
          {{ (row.modules as string[]).map((m) => moduleLabel(m, t, te)).join('、') }}
        </template>
      </el-table-column>
      <el-table-column :label="t('ui.ops.tenant.column.user_limit')" width="100" prop="userLimit" />
      <el-table-column :label="t('ui.ops.tenant.column.valid_until')" min-width="150">
        <template #default="{ row }">{{ formatDateTime(row.validUntil) }}</template>
      </el-table-column>
      <el-table-column :label="t('ui.ops.tenant.column.status')" width="150">
        <template #default="{ row }">
          <el-tag
            class="tenants-page__phase"
            :type="phaseTagType(phaseOf(asTenant(row)))"
            size="small"
          >
            {{ t(`ui.ops.tenant.phase.${phaseOf(asTenant(row))}`) }}
          </el-tag>
          <el-tag
            v-if="row.provisionStatus !== 'succeeded'"
            class="tenants-page__provision"
            :type="row.provisionStatus === 'failed' ? 'danger' : 'warning'"
            size="small"
          >
            {{ t(`ui.ops.tenant.provision.${row.provisionStatus}`) }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column :label="t('common.label.actions')" width="220" fixed="right">
        <template #default="{ row }">
          <el-button
            class="tenants-page__detail"
            link
            type="primary"
            @click="openDetail(asTenant(row))"
          >
            {{ t('common.action.view') }}
          </el-button>
          <el-button
            class="tenants-page__extend"
            link
            type="primary"
            @click="openExtend(asTenant(row))"
          >
            {{ t('ui.ops.tenant.action.extend') }}
          </el-button>
          <el-button
            class="tenants-page__toggle"
            link
            :type="row.status === 'active' ? 'danger' : 'primary'"
            :loading="busyId === row.id"
            @click="toggle(asTenant(row))"
          >
            {{
              t(
                row.status === 'active'
                  ? 'ui.ops.tenant.action.disable'
                  : 'ui.ops.tenant.action.enable',
              )
            }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>

    <div v-if="loadFailed" class="tenants-page__retry">
      <el-button link type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
    </div>
    <el-pagination
      v-if="total > PAGE_SIZE"
      class="tenants-page__pager"
      background
      layout="total, prev, pager, next"
      :total="total"
      :page-size="PAGE_SIZE"
      :current-page="page"
      @current-change="changePage"
    />

    <TenantCreateDialog v-model="createVisible" @created="onCreated" />
    <TenantExtendDialog v-model="extendVisible" :tenant="extendTarget" @extended="onExtended" />
    <TenantDetailDrawer v-model="detailVisible" :tenant-id="detailId" @changed="load" />
  </el-card>
</template>

<style scoped>
.tenants-page__header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.tenants-page__title {
  font-size: var(--el-font-size-large);
  font-weight: 600;
}

.tenants-page__keyword {
  width: 240px;
}

.tenants-page__status {
  width: 140px;
}

.tenants-page__provision {
  margin-left: 4px;
}

.tenants-page__retry {
  margin-top: 12px;
  text-align: center;
}

.tenants-page__pager {
  justify-content: flex-end;
  margin-top: 16px;
}
</style>
