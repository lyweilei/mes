<script setup lang="ts">
// 用户管理（FE-103 / ADR 0087）：用户是 Schema 记录，列表 / 筛选 / 新增 / 修改由通用记录页渲染；
// 本页只补三件事：已用 / 购买数（满额禁用新增）、换绑手机号、启用 / 停用。用户不能删除，只能停用。
import type { UserQuotaDto } from '@mes/api-client'
import type { RecordData } from '@mes/shared'
import { computed, ref, shallowRef, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import ImportButton from '@/platform/import-wizard/ImportButton.vue'
import RecordListPage from '@/platform/record-page/RecordListPage.vue'

import UserPhoneChangeDialog, {
  type PhoneChangeTarget,
} from '../components/UserPhoneChangeDialog.vue'
import { userPage } from './record-pages'
import { isUserEnabled, toggleUser } from './user-toggle'

const { t } = useI18n()
const api = useApi()
const list = useTemplateRef<InstanceType<typeof RecordListPage>>('list')

const quota = ref<UserQuotaDto | null>(null)
const phoneDialogOpen = ref(false)
const phoneUser = shallowRef<PhoneChangeTarget | null>(null)
const quotaText = computed(() =>
  quota.value === null
    ? ''
    : quota.value.limit === null || quota.value.limit === undefined
      ? t('ui.basedata.user.quota_unlimited', { used: quota.value.used })
      : t('ui.basedata.user.quota', { used: quota.value.used, limit: quota.value.limit }),
)
const quotaFull = computed(() => quota.value !== null && !quota.value.canAdd)

async function loadQuota(): Promise<void> {
  try {
    quota.value = await api.basedata.getUserQuota()
  } catch (error) {
    // 已用 / 购买只是提示，失败不阻塞用户列表
    notifyError(error, t)
  }
}

async function refresh(): Promise<void> {
  await Promise.all([list.value?.reload(), loadQuota()])
}

/** 列表行不带版本号：打开前重新读取最新资料，换绑才能带回 version（与启用 / 停用一致） */
async function openChangePhone(user: RecordData): Promise<void> {
  try {
    const current = await api.basedata.getUser(user.id)
    phoneUser.value = {
      id: current.id,
      phone: String(current.values.phone ?? ''),
      version: current.version ?? null,
    }
    phoneDialogOpen.value = true
  } catch (error) {
    notifyError(error, t)
  }
}

/** 启用 / 停用见 user-toggle.ts；结束后重新加载列表与已用数 */
const toggle = (user: RecordData): Promise<void> => toggleUser(api, t, user, refresh)

void loadQuota()
</script>

<template>
  <RecordListPage ref="list" :config="userPage" :create-disabled="quotaFull" @saved="loadQuota">
    <template #toolbar>
      <ImportButton
        v-permission="'basedata.user.create'"
        :object-code="userPage.objectCode"
        @imported="refresh"
      />
      <el-tag v-if="quota" class="user-list__quota" :type="quotaFull ? 'danger' : 'info'">
        {{ quotaText }}
      </el-tag>
      <el-text v-if="quotaFull" type="danger" class="user-list__quota-full">
        {{ t('ui.basedata.user.quota_full') }}
      </el-text>
    </template>
    <template #rowActions="{ row }">
      <el-button
        v-permission="'basedata.user.update'"
        link
        type="primary"
        @click="openChangePhone(row as RecordData)"
      >
        {{ t('ui.basedata.user.action.change_phone') }}
      </el-button>
      <el-button
        v-if="!(row as RecordData).values.isTenantAdmin"
        v-permission="'basedata.user.update'"
        link
        :type="isUserEnabled(row as RecordData) ? 'danger' : 'primary'"
        @click="toggle(row as RecordData)"
      >
        {{
          t(
            isUserEnabled(row as RecordData)
              ? 'ui.basedata.user.action.disable'
              : 'ui.basedata.user.action.enable',
          )
        }}
      </el-button>
    </template>
  </RecordListPage>
  <UserPhoneChangeDialog v-model:open="phoneDialogOpen" :user="phoneUser" @changed="refresh" />
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.user-list__quota {
  @apply tw:mr-ui-sm;
}

.user-list__quota-full {
  @apply tw:mr-ui-sm;
}
</style>
