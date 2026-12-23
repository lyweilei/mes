<script setup lang="ts">
// 个人中心（FE-111，F-A05）：账号信息与会话管理——查看本人当前有效的登录会话，下线其他设备（ADR 0046 #4）。
// 当前会话不能在这里下线（用退出登录）；下线立即生效，被下线的设备下次请求即回登录页。
import type { SessionInfo } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { useShellStore } from '@/platform/layout/shell.store'
import { maskPhone } from '@/platform/layout/user-display'

import SetPasswordCard from './SetPasswordCard.vue'
import { describeUserAgent } from './session-display'

const { t, locale } = useI18n()
const api = useApi()
const shell = useShellStore()

const sessions = shallowRef<SessionInfo[]>([])
const loading = ref(false)
const failed = ref(false)

const phone = computed(() => (shell.user ? maskPhone(shell.user.phone) : ''))
const hasOthers = computed(() => sessions.value.some((session) => !session.isCurrent))
const asSession = (row: unknown): SessionInfo => row as SessionInfo

function formatTime(value: string): string {
  return new Intl.DateTimeFormat(locale.value, { dateStyle: 'medium', timeStyle: 'short' }).format(
    new Date(value),
  )
}

const deviceText = (session: SessionInfo): string =>
  describeUserAgent(session.userAgent, t('ui.auth.profile.session.wechat')) ??
  t('ui.auth.profile.session.unknown_device')

async function load(): Promise<void> {
  loading.value = true
  failed.value = false
  try {
    sessions.value = await api.auth.listSessions()
  } catch (error) {
    failed.value = true
    notifyError(error, t)
  } finally {
    loading.value = false
  }
}

async function confirm(message: string): Promise<boolean> {
  return ElMessageBox.confirm(message, {
    type: 'warning',
    confirmButtonText: t('ui.auth.profile.session.revoke'),
    cancelButtonText: t('common.action.cancel'),
  }).then(
    () => true,
    () => false,
  )
}

async function revoke(session: SessionInfo): Promise<void> {
  if (
    !(await confirm(t('ui.auth.profile.session.revoke_confirm', { device: deviceText(session) })))
  ) {
    return
  }
  try {
    await api.auth.revokeSession(session.id)
    ElMessage.success(t('ui.auth.profile.session.revoked'))
  } catch (error) {
    notifyError(error, t)
  }
  await load()
}

async function revokeOthers(): Promise<void> {
  if (!(await confirm(t('ui.auth.profile.session.revoke_others_confirm')))) {
    return
  }
  try {
    const { count } = await api.auth.revokeOtherSessions()
    ElMessage.success(t('ui.auth.profile.session.revoked_count', { count }))
  } catch (error) {
    notifyError(error, t)
  }
  await load()
}

void load()
</script>

<template>
  <div class="profile">
    <el-card :header="t('ui.auth.profile.title')" class="profile__card">
      <el-descriptions :column="1">
        <el-descriptions-item :label="t('ui.auth.profile.phone')">{{ phone }}</el-descriptions-item>
      </el-descriptions>
    </el-card>
    <set-password-card />
    <el-card :header="t('ui.auth.profile.session.title')">
      <div class="profile__toolbar">
        <span class="profile__hint">{{ t('ui.auth.profile.session.hint') }}</span>
        <el-button type="danger" plain :disabled="!hasOthers" @click="revokeOthers">
          {{ t('ui.auth.profile.session.revoke_others') }}
        </el-button>
      </div>
      <el-result v-if="failed" icon="error" :title="t('ui.auth.profile.session.load_failed')">
        <template #extra>
          <el-button type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
        </template>
      </el-result>
      <el-table
        v-else
        v-loading="loading"
        :data="sessions"
        row-key="id"
        :empty-text="t('common.state.empty')"
      >
        <el-table-column :label="t('ui.auth.profile.session.column.device')" min-width="200">
          <template #default="{ row }">
            {{ deviceText(asSession(row)) }}
            <el-tag v-if="row.isCurrent" size="small" type="success" class="profile__tag">
              {{ t('ui.auth.profile.session.current') }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column
          :label="t('ui.auth.profile.session.column.ip')"
          prop="ipAddress"
          width="150"
        />
        <el-table-column :label="t('ui.auth.profile.session.column.created_at')" width="170">
          <template #default="{ row }">{{ formatTime(row.createdAt) }}</template>
        </el-table-column>
        <el-table-column :label="t('ui.auth.profile.session.column.last_active_at')" width="170">
          <template #default="{ row }">{{ formatTime(row.lastActiveAt) }}</template>
        </el-table-column>
        <el-table-column :label="t('ui.auth.profile.session.column.expires_at')" width="170">
          <template #default="{ row }">{{ formatTime(row.expiresAt) }}</template>
        </el-table-column>
        <el-table-column :label="t('common.label.actions')" width="100" fixed="right">
          <template #default="{ row }">
            <el-button v-if="!row.isCurrent" link type="danger" @click="revoke(asSession(row))">
              {{ t('ui.auth.profile.session.revoke') }}
            </el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
  </div>
</template>

<style scoped>
.profile {
  display: flex;
  flex-direction: column;
  gap: var(--el-spacing-md, 12px);
}

.profile__toolbar {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  align-items: center;
  justify-content: space-between;
  margin-bottom: var(--el-spacing-md, 12px);
}

.profile__hint {
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}

.profile__tag {
  margin-left: var(--el-spacing-xs, 4px);
}
</style>
