<script setup lang="ts">
// 消息中心入口（FE-203，F-K12）：顶栏铃铛显示未读数，点开抽屉看消息列表、标记已读、跳转单据；
// 经 SignalR 实时接收新消息。推送连接失败不影响使用：打开抽屉与重连后都会重读服务端数据。
import { Bell } from '@element-plus/icons-vue'
import type { NotificationDto } from '@mes/api-client'
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'
import { inject } from 'vue'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { useAuthSession } from '@/platform/auth/auth-context'
import { useShellStore } from '@/platform/layout/shell.store'

import { messageRoute } from './message-links'
import { createMessageHubFactory, MESSAGE_HUB_FACTORY, type MessageHub } from './message-hub'
import { useMessageStore, type MessageFilter } from './message.store'

const { t, te } = useI18n()
const api = useApi()
const router = useRouter()
const session = useAuthSession()
const store = useMessageStore()
const shell = useShellStore()
const hubFactory =
  inject(MESSAGE_HUB_FACTORY, null) ??
  (session.getAccessToken ? createMessageHubFactory(session.getAccessToken) : null)

const open = ref(false)
let hub: MessageHub | null = null

async function run(action: () => Promise<void>): Promise<void> {
  try {
    await action()
  } catch (error) {
    notifyError(error, t)
  }
}

// 未读数读取失败（如网络抖动）不打扰用户，下次推送或打开抽屉时会再读
const refreshUnread = (): Promise<void> => store.refreshUnread(api.kernel).catch(() => undefined)

function onOpen(): void {
  void run(async () => {
    await store.reload(api.kernel)
    await store.refreshUnread(api.kernel)
  })
}

function toggle(): void {
  open.value = !open.value
  if (open.value) {
    onOpen()
  }
}

function changeFilter(value: string | number | boolean | undefined): void {
  store.setFilter(value as MessageFilter)
  void run(() => store.reload(api.kernel))
}

// 分钟精度的本地时间；platform 不能引用 modules 里的格式化函数
function formatTime(value: string): string {
  const d = new Date(value)
  const p = (n: number): string => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`
}

const titleOf = (m: NotificationDto): string => (te(m.titleKey) ? t(m.titleKey, { ...m.args }) : '')
const bodyOf = (m: NotificationDto): string =>
  m.bodyKey && te(m.bodyKey) ? t(m.bodyKey, { ...m.args }) : ''

async function activate(message: NotificationDto): Promise<void> {
  const route = messageRoute(message)
  try {
    await store.markRead(api.kernel, message.id)
  } catch (error) {
    notifyError(error, t)
    return
  }
  if (route) {
    open.value = false
    if (router.currentRoute.value.path === route) {
      // 已经在目标页：路由不变，页面不会自己刷新，让内容区重新挂载以载入新单据
      shell.reloadView()
    } else {
      await router.push(route)
    }
  }
}

onMounted(() => {
  void refreshUnread()
  if (!hubFactory) {
    return
  }
  hub = hubFactory({
    onPush: (push) => store.receive(push),
    // 重连期间错过的推送不会补发，以服务端的未读数为准；抽屉开着时列表也一并刷新
    onConnected: () => {
      void refreshUnread()
      if (open.value) {
        void run(() => store.reload(api.kernel))
      }
    },
  })
  void hub.start()
})

onBeforeUnmount(() => {
  void hub?.stop()
  hub = null
})
</script>

<template>
  <div class="message-bell">
    <el-badge :value="store.unread" :max="99" :hidden="store.unread === 0">
      <el-button
        class="message-bell__button"
        circle
        :icon="Bell"
        :aria-label="t('ui.kernel.messages.title')"
        @click="toggle"
      />
    </el-badge>
    <el-drawer
      v-model="open"
      class="message-bell__drawer"
      :title="t('ui.kernel.messages.title')"
      size="420px"
      append-to-body
    >
      <div class="message-bell__toolbar">
        <el-radio-group :model-value="store.filter" size="small" @change="changeFilter">
          <el-radio-button value="all">{{ t('ui.kernel.messages.filter.all') }}</el-radio-button>
          <el-radio-button value="unread">
            {{ t('ui.kernel.messages.filter.unread') }}
          </el-radio-button>
        </el-radio-group>
        <el-button
          class="message-bell__read-all"
          link
          type="primary"
          :disabled="store.unread === 0"
          @click="run(() => store.markAllRead(api.kernel))"
        >
          {{ t('ui.kernel.messages.read_all') }}
        </el-button>
      </div>
      <el-empty
        v-if="!store.items.length && !store.loading"
        :description="t('common.state.empty')"
      />
      <ul v-else v-loading="store.loading && !store.items.length" class="message-bell__list">
        <li
          v-for="message in store.items"
          :key="message.id"
          class="message-bell__item"
          :class="{ 'message-bell__item--unread': !message.isRead }"
          @click="activate(message)"
        >
          <div class="message-bell__item-title">
            <span v-if="!message.isRead" class="message-bell__dot" />
            {{ titleOf(message) }}
          </div>
          <div v-if="bodyOf(message)" class="message-bell__item-body">{{ bodyOf(message) }}</div>
          <div class="message-bell__item-time">{{ formatTime(message.createdAt) }}</div>
        </li>
      </ul>
      <div v-if="store.items.length" class="message-bell__more">
        <el-button
          v-if="!store.finished"
          class="message-bell__load-more"
          link
          :loading="store.loading"
          @click="run(() => store.loadMore(api.kernel))"
        >
          {{ t('ui.kernel.messages.load_more') }}
        </el-button>
        <span v-else class="message-bell__end">{{ t('ui.kernel.messages.no_more') }}</span>
      </div>
    </el-drawer>
  </div>
</template>

<style scoped>
.message-bell {
  display: inline-flex;
  margin-right: 16px;
}

.message-bell__toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 12px;
}

.message-bell__list {
  margin: 0;
  padding: 0;
  list-style: none;
}

.message-bell__item {
  padding: 10px 8px;
  border-bottom: 1px solid var(--el-border-color-lighter);
  cursor: pointer;
}

.message-bell__item:hover {
  background-color: var(--el-fill-color-light);
}

.message-bell__item-title {
  display: flex;
  align-items: center;
  gap: 6px;
  color: var(--el-text-color-regular);
}

.message-bell__item--unread .message-bell__item-title {
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.message-bell__dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background-color: var(--el-color-danger);
}

.message-bell__item-body {
  margin-top: 4px;
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}

.message-bell__item-time {
  margin-top: 4px;
  font-size: var(--el-font-size-extra-small);
  color: var(--el-text-color-placeholder);
}

.message-bell__more {
  padding: 12px 0;
  text-align: center;
}

.message-bell__end {
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-placeholder);
}
</style>
