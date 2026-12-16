import type { NotificationDto } from '@mes/api-client'
import { defineStore } from 'pinia'
import { ref } from 'vue'

import type { ApiClients } from '@/platform/api/api-clients'

import type { NotificationPushDto } from './message-hub'

export const MESSAGE_PAGE_SIZE = 20
/** 列表在内存里最多保留的条数，实时推送不会让长期开着的页面无限增长 */
const MAX_ITEMS = 200

export type MessageApi = Pick<
  ApiClients['kernel'],
  'listMessages' | 'getUnreadMessageCount' | 'markMessageRead' | 'markAllMessagesRead'
>
export type MessageFilter = 'all' | 'unread'

/**
 * 消息中心状态（FE-203，F-K12）：未读数、消息列表（游标分页，新的在前）。
 * 未读数以服务端为准：打开时与重连后读取，实时推送带回推送后的未读数。
 */
export const useMessageStore = defineStore('messages', () => {
  const items = ref<NotificationDto[]>([])
  const unread = ref(0)
  const filter = ref<MessageFilter>('all')
  const loading = ref(false)
  const finished = ref(false)
  /** 递增的加载序号：切换筛选后，旧请求的结果丢弃 */
  let generation = 0

  async function refreshUnread(api: MessageApi): Promise<void> {
    unread.value = (await api.getUnreadMessageCount()).count
  }

  async function fetchPage(api: MessageApi, reset: boolean): Promise<void> {
    if (loading.value && !reset) {
      return
    }
    const mine = ++generation
    loading.value = true
    try {
      const beforeId = reset ? undefined : items.value[items.value.length - 1]?.id
      const page = await api.listMessages(filter.value === 'unread', MESSAGE_PAGE_SIZE, beforeId)
      if (mine !== generation) {
        return
      }
      items.value = reset ? page : [...items.value, ...page.filter((m) => !has(m.id))]
      finished.value = page.length < MESSAGE_PAGE_SIZE
    } finally {
      if (mine === generation) {
        loading.value = false
      }
    }
  }

  const has = (id: string): boolean => items.value.some((m) => m.id === id)

  const reload = (api: MessageApi): Promise<void> => fetchPage(api, true)
  const loadMore = (api: MessageApi): Promise<void> =>
    finished.value ? Promise.resolve() : fetchPage(api, false)

  function setFilter(value: MessageFilter): void {
    filter.value = value
  }

  async function markRead(api: MessageApi, id: string): Promise<void> {
    const target = items.value.find((m) => m.id === id)
    if (!target || target.isRead) {
      return
    }
    await api.markMessageRead(id)
    target.isRead = true
    if (filter.value === 'unread') {
      items.value = items.value.filter((m) => m.id !== id)
    }
    unread.value = Math.max(0, unread.value - 1)
  }

  async function markAllRead(api: MessageApi): Promise<void> {
    await api.markAllMessagesRead()
    items.value = filter.value === 'unread' ? [] : items.value.map((m) => ({ ...m, isRead: true }))
    unread.value = 0
  }

  /** 实时推送：新消息放到最前（已在列表中的不重复），未读数取服务端给出的值 */
  function receive(push: NotificationPushDto): void {
    unread.value = push.unreadCount
    if (has(push.notification.id)) {
      return
    }
    // 「未读」筛选下新消息一定是未读；全部下直接插入。无论哪种，新消息都比已加载的更新
    items.value = [push.notification, ...items.value].slice(0, MAX_ITEMS)
  }

  function reset(): void {
    generation++
    items.value = []
    unread.value = 0
    filter.value = 'all'
    loading.value = false
    finished.value = false
  }

  return {
    items,
    unread,
    filter,
    loading,
    finished,
    refreshUnread,
    reload,
    loadMore,
    setFilter,
    markRead,
    markAllRead,
    receive,
    reset,
  }
})
