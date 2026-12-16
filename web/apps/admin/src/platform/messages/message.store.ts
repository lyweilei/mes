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
  /** 列表请求在途期间收到的推送：响应是请求时刻的快照，不含这些消息，返回后要并回去 */
  let pushedDuringLoad: NotificationDto[] = []
  /** 正在标记已读的消息，连点只发一次请求、未读数只减一次 */
  const marking = new Set<string>()
  /** 列表请求在途期间已成功标记已读的消息：响应是更早的快照，其中它们仍是未读，要改回来 */
  let readDuringLoad = new Set<string>()
  /** 未读数的版本：推送与已读操作都会改变未读数，在途的未读数请求是更早的快照，不能覆盖较新的数值 */
  let countEpoch = 0
  /** 收到推送的次数：单条已读请求在途时有推送到达，推送里的未读数已排除正在读的那条，不能再减一次 */
  let pushCount = 0
  /** 会话（重置）版本：账号切换后，上一个账号发起、仍在途的操作不能再改本账号的状态 */
  let sessionEpoch = 0

  async function refreshUnread(api: MessageApi): Promise<void> {
    const epoch = countEpoch
    const { count } = await api.getUnreadMessageCount()
    if (epoch === countEpoch) {
      unread.value = count
    }
  }

  async function fetchPage(api: MessageApi, reset: boolean): Promise<void> {
    if (loading.value && !reset) {
      return
    }
    const mine = ++generation
    loading.value = true
    pushedDuringLoad = []
    readDuringLoad = new Set()
    try {
      const beforeId = reset ? undefined : items.value[items.value.length - 1]?.id
      const page = await api.listMessages(filter.value === 'unread', MESSAGE_PAGE_SIZE, beforeId)
      if (mine !== generation) {
        return
      }
      // 响应里已被本地标记已读的消息按已读处理；「未读」筛选下直接去掉
      const settled = (m: NotificationDto): NotificationDto =>
        readDuringLoad.has(m.id) ? { ...m, isRead: true } : m
      const visible = (m: NotificationDto): boolean =>
        !(filter.value === 'unread' && readDuringLoad.has(m.id))
      if (reset) {
        const ids = new Set(page.map((m) => m.id))
        // 缓冲按到达顺序记录，列表是新的在前，所以倒序并回
        items.value = [...[...pushedDuringLoad].reverse().filter((m) => !ids.has(m.id)), ...page]
          .map(settled)
          .filter(visible)
      } else {
        items.value = [...items.value, ...page.filter((m) => !has(m.id)).map(settled)].filter(
          visible,
        )
      }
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
    if (!target || target.isRead || marking.has(id)) {
      return
    }
    marking.add(id)
    const pushesBefore = pushCount
    const session = sessionEpoch
    try {
      await api.markMessageRead(id)
    } finally {
      marking.delete(id)
    }
    if (session !== sessionEpoch) {
      return
    }
    // 请求期间可能已被「全部已读」或重新加载处理，只对仍未读的那条扣减
    const current = items.value.find((m) => m.id === id)
    if (!current || current.isRead) {
      return
    }
    current.isRead = true
    countEpoch++
    readDuringLoad.add(id)
    if (pushCount === pushesBefore) {
      unread.value = Math.max(0, unread.value - 1)
    } else {
      // 期间有推送，其未读数与本次已读的先后无法判断：以服务端为准
      await refreshUnread(api).catch(() => undefined)
    }
    if (filter.value === 'unread') {
      items.value = items.value.filter((m) => m.id !== id)
      // 可见的一页读完而服务端还有未读：取下一页，不能留空列表
      if (items.value.length === 0 && !finished.value) {
        await reload(api).catch(() => undefined)
      }
    }
  }

  async function markAllRead(api: MessageApi): Promise<void> {
    const session = sessionEpoch
    await api.markAllMessagesRead()
    if (session !== sessionEpoch) {
      return
    }
    countEpoch++
    items.value = filter.value === 'unread' ? [] : items.value.map((m) => ({ ...m, isRead: true }))
    unread.value = 0
    // 请求在途时到达的消息，服务端是否已把它算进「全部」取决于先后，本地无法判断：完成后以服务端为准重读。
    // 操作本身已成功，重读失败不算失败，等下次推送或打开抽屉再校准
    await Promise.all([refreshUnread(api), reload(api)]).catch(() => undefined)
  }

  /** 实时推送：新消息放到最前（已在列表中的不重复），未读数取服务端给出的值 */
  function receive(push: NotificationPushDto): void {
    countEpoch++
    pushCount++
    unread.value = push.unreadCount
    if (has(push.notification.id)) {
      return
    }
    // 「未读」筛选下新消息一定是未读；全部下直接插入。无论哪种，新消息都比已加载的更新
    if (loading.value) {
      pushedDuringLoad.push(push.notification)
    }
    const next = [push.notification, ...items.value]
    // 有分页请求在途时不截断：请求已按当前尾部取了游标，此时截掉尾部会让返回的页与列表之间出现缺口。
    // 请求结束后的下一次推送再截；截断后尾部变了，之后还要能继续往后翻，不能再算「没有更多」
    if (loading.value || next.length <= MAX_ITEMS) {
      items.value = next
      return
    }
    finished.value = false
    items.value = next.slice(0, MAX_ITEMS)
  }

  function reset(): void {
    generation++
    countEpoch++
    sessionEpoch++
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
