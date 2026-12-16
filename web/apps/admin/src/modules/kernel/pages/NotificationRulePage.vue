<script setup lang="ts">
// 通知规则配置（FE-204，F-K12）：选事件 → 开关 → 选接收人（角色 / 指定用户 / 单据负责人）→ 保存。
// 修改只影响之后触发的事件；已保存过的规则保存时带回 version（乐观并发）。
import {
  isProblemDetails,
  type NotificationRuleDto,
  type RoleSummaryDto,
  type UserDto,
} from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

import {
  MAX_RECIPIENTS,
  overLimit,
  recipientCount,
  toDraft,
  toSaveRequest,
  type NotificationDraft,
} from '../components/notification-draft'

const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'
const PAGE_SIZE = 200
/** 最多读取的用户页数（共 1000 人）；超出的接收人仍保留，只是不在候选里 */
const MAX_PAGES = 5

const { t, te } = useI18n()
const api = useApi()

const rules = shallowRef<NotificationRuleDto[]>([])
const users = shallowRef<UserDto[]>([])
const roles = shallowRef<RoleSummaryDto[]>([])
const selectedCode = ref<string | null>(null)
const draft = ref<NotificationDraft>({ isEnabled: true, roleIds: [], userIds: [], owner: false })
const version = ref<number | null>(null)
const loading = ref(false)
const failed = ref(false)
const saving = ref(false)

const selected = computed(() => rules.value.find((r) => r.eventCode === selectedCode.value))
const count = computed(() => recipientCount(draft.value))
const tooMany = computed(() => overLimit(draft.value))
const noRecipient = computed(() => draft.value.isEnabled && count.value === 0)

// 候选里没有的 ID（如无用户 / 角色查看权限，或用户已被删除）仍作为选项保留，避免保存时被悄悄丢掉
const roleOptions = computed(() =>
  options(roles.value, draft.value.roleIds, (r) =>
    r.nameKey && te(r.nameKey) ? t(r.nameKey) : r.name,
  ),
)
const userOptions = computed(() => options(users.value, draft.value.userIds, (u) => u.name))

function options<T extends { id: string }>(
  items: T[],
  chosen: string[],
  label: (item: T) => string,
): { id: string; label: string }[] {
  const known = new Set(items.map((i) => i.id))
  return [
    ...items.map((i) => ({ id: i.id, label: label(i) })),
    ...chosen
      .filter((id) => !known.has(id))
      .map((id) => ({ id, label: t('ui.kernel.notification_rule.unknown_recipient') })),
  ]
}

const ruleName = (r: NotificationRuleDto): string => (te(r.nameKey) ? t(r.nameKey) : r.eventCode)

function select(r: NotificationRuleDto): void {
  selectedCode.value = r.eventCode
  draft.value = toDraft(r)
  version.value = r.version ?? null
}

async function loadUsers(): Promise<UserDto[]> {
  const all: UserDto[] = []
  for (let page = 1; page <= MAX_PAGES; page++) {
    const result = await api.basedata.listUsers(undefined, undefined, undefined, page, PAGE_SIZE)
    all.push(...result.items)
    if (all.length >= result.total) {
      break
    }
  }
  return all
}

async function load(keep: string | null = selectedCode.value): Promise<void> {
  loading.value = true
  failed.value = false
  try {
    // 候选列表各自需要用户 / 角色的查看权限；缺权限时只是没有候选，不影响查看规则
    const [list, userList, roleList] = await Promise.all([
      api.kernel.listNotificationRules(),
      loadUsers().catch(() => [] as UserDto[]),
      api.kernel.listRoles().catch(() => [] as RoleSummaryDto[]),
    ])
    rules.value = list
    users.value = userList
    roles.value = roleList
    const target = list.find((r) => r.eventCode === keep) ?? list[0]
    if (target) {
      select(target)
    }
  } catch (error) {
    failed.value = true
    notifyError(error, t)
  } finally {
    loading.value = false
  }
}

async function save(): Promise<void> {
  const rule = selected.value
  if (!rule || tooMany.value) {
    return
  }
  const code = rule.eventCode
  saving.value = true
  try {
    const saved = await api.kernel.saveNotificationRule(
      code,
      toSaveRequest(draft.value, rule.hasOwner, version.value),
    )
    ElMessage.success(t('common.message.saved'))
    rules.value = rules.value.map((r) => (r.eventCode === code ? saved : r))
    // 等待期间若已切到别的事件，不覆盖当前草稿
    if (selectedCode.value === code) {
      select(saved)
    }
  } catch (error) {
    await onSaveFailed(error, code)
  } finally {
    saving.value = false
  }
}

async function onSaveFailed(error: unknown, code: string): Promise<void> {
  if (isProblemDetails(error) && error.code === CONCURRENCY_CONFLICT) {
    const reload = await ElMessageBox.confirm(errorText(error, t), {
      type: 'warning',
      confirmButtonText: t('common.action.reload'),
      cancelButtonText: t('common.action.cancel'),
    }).then(
      () => true,
      () => false,
    )
    if (reload) {
      await load(code)
    }
    return
  }
  notifyError(error, t)
}

void load()
</script>

<template>
  <el-card :header="t('ui.kernel.notification_rule.title')">
    <el-result v-if="failed" icon="error" :title="t('ui.kernel.notification_rule.load_failed')">
      <template #extra>
        <el-button type="primary" @click="load()">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <el-empty
      v-else-if="!loading && rules.length === 0"
      :description="t('ui.kernel.notification_rule.empty')"
    />
    <div v-else v-loading="loading" class="notification-page">
      <el-menu class="notification-page__events" :default-active="selectedCode ?? ''">
        <el-menu-item v-for="r in rules" :key="r.eventCode" :index="r.eventCode" @click="select(r)">
          <span>{{ ruleName(r) }}</span>
          <el-tag v-if="!r.isConfigured" size="small" type="info" class="notification-page__tag">
            {{ t('ui.kernel.notification_rule.default') }}
          </el-tag>
          <el-tag
            v-else-if="!r.isEnabled"
            size="small"
            type="warning"
            class="notification-page__tag"
          >
            {{ t('ui.kernel.notification_rule.disabled') }}
          </el-tag>
        </el-menu-item>
      </el-menu>
      <el-form
        v-if="selected"
        class="notification-page__editor"
        label-position="top"
        @submit.prevent
      >
        <el-form-item :label="t('ui.kernel.notification_rule.enabled')">
          <el-switch v-model="draft.isEnabled" data-field="enabled" />
          <span class="notification-page__hint">{{
            t('ui.kernel.notification_rule.enabled_hint')
          }}</span>
        </el-form-item>
        <el-form-item :label="t('ui.kernel.notification_rule.roles')">
          <el-select
            v-model="draft.roleIds"
            multiple
            filterable
            clearable
            data-field="roles"
            :placeholder="t('ui.kernel.notification_rule.roles_placeholder')"
            class="notification-page__select"
          >
            <el-option v-for="o in roleOptions" :key="o.id" :label="o.label" :value="o.id" />
          </el-select>
        </el-form-item>
        <el-form-item :label="t('ui.kernel.notification_rule.users')">
          <el-select
            v-model="draft.userIds"
            multiple
            filterable
            clearable
            data-field="users"
            :placeholder="t('ui.kernel.notification_rule.users_placeholder')"
            class="notification-page__select"
          >
            <el-option v-for="o in userOptions" :key="o.id" :label="o.label" :value="o.id" />
          </el-select>
        </el-form-item>
        <el-form-item v-if="selected.hasOwner" :label="t('ui.kernel.notification_rule.owner')">
          <el-checkbox v-model="draft.owner" data-field="owner">
            {{ t('ui.kernel.notification_rule.owner_label') }}
          </el-checkbox>
        </el-form-item>
        <el-alert
          v-if="tooMany"
          type="error"
          :closable="false"
          show-icon
          data-field="too_many"
          :title="t('ui.kernel.notification_rule.too_many', { max: MAX_RECIPIENTS })"
          class="notification-page__alert"
        />
        <el-alert
          v-else-if="noRecipient"
          type="warning"
          :closable="false"
          show-icon
          data-field="no_recipient"
          :title="t('ui.kernel.notification_rule.no_recipient')"
          class="notification-page__alert"
        />
        <el-form-item>
          <el-button
            v-permission="'kernel.notification_rule.manage'"
            type="primary"
            data-action="save"
            :loading="saving"
            :disabled="tooMany"
            @click="save"
          >
            {{ t('common.action.save') }}
          </el-button>
        </el-form-item>
      </el-form>
    </div>
  </el-card>
</template>

<style scoped>
.notification-page {
  display: flex;
  gap: var(--el-spacing-lg, 24px);
  min-height: 240px;
}

.notification-page__events {
  flex: none;
  width: 260px;
}

.notification-page__editor {
  flex: 1;
  min-width: 0;
}

.notification-page__select {
  width: 100%;
  max-width: 560px;
}

.notification-page__tag {
  margin-left: var(--el-spacing-sm, 8px);
}

.notification-page__alert {
  margin-bottom: var(--el-spacing-md, 12px);
}

.notification-page__hint {
  margin-left: var(--el-spacing-md, 12px);
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}
</style>
