import type { NotificationDto } from '@mes/api-client'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { MESSAGE_PAGE_SIZE, useMessageStore, type MessageApi } from './message.store'

const msg = (id: string, isRead = false): NotificationDto => ({
  id,
  titleKey: 'ui.kernel.notification.approval_todo.title',
  args: {},
  category: 'approval',
  createdAt: '2026-12-16T08:00:00Z',
  isRead,
})

function makeApi(overrides: Partial<MessageApi> = {}): MessageApi {
  return {
    listMessages: vi.fn(() => Promise.resolve([])),
    getUnreadMessageCount: vi.fn(() => Promise.resolve({ count: 3 })),
    markMessageRead: vi.fn(() => Promise.resolve()),
    markAllMessagesRead: vi.fn(() => Promise.resolve()),
    ...overrides,
  }
}

describe('message store', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('读取未读数', async () => {
    const store = useMessageStore()
    await store.refreshUnread(makeApi())
    expect(store.unread).toBe(3)
  })

  it('满一页时可继续加载，按最后一条的 ID 翻页并去重；不满一页即结束', async () => {
    const first = Array.from({ length: MESSAGE_PAGE_SIZE }, (_, i) => msg(`m${i}`))
    const listMessages = vi
      .fn()
      .mockResolvedValueOnce(first)
      .mockResolvedValueOnce([msg('m19'), msg('older')])
    const api = makeApi({ listMessages })
    const store = useMessageStore()

    await store.reload(api)
    expect(store.finished).toBe(false)
    await store.loadMore(api)

    expect(listMessages).toHaveBeenLastCalledWith(false, MESSAGE_PAGE_SIZE, 'm19')
    expect(store.items.map((m) => m.id)).toHaveLength(MESSAGE_PAGE_SIZE + 1)
    expect(store.finished).toBe(true)
    await store.loadMore(api)
    expect(listMessages).toHaveBeenCalledTimes(2)
  })

  it('标记已读：本地置已读、未读数减一；已读的不再请求', async () => {
    const api = makeApi({
      listMessages: vi.fn(() => Promise.resolve([msg('a'), msg('b', true)])),
      getUnreadMessageCount: vi
        .fn()
        .mockResolvedValueOnce({ count: 3 })
        .mockResolvedValue({ count: 2 }),
    })
    const store = useMessageStore()
    await store.reload(api)
    await store.refreshUnread(api)

    await store.markRead(api, 'a')
    await store.markRead(api, 'a')
    await store.markRead(api, 'b')

    expect(api.markMessageRead).toHaveBeenCalledTimes(1)
    expect(store.items[0]?.isRead).toBe(true)
    await vi.waitFor(() => expect(store.unread).toBe(2))
  })

  it('未读筛选下标记已读后该条移出列表', async () => {
    const api = makeApi({ listMessages: vi.fn(() => Promise.resolve([msg('a')])) })
    const store = useMessageStore()
    store.setFilter('unread')
    await store.reload(api)
    expect(api.listMessages).toHaveBeenCalledWith(true, MESSAGE_PAGE_SIZE, undefined)

    await store.markRead(api, 'a')
    expect(store.items).toHaveLength(0)
  })

  it('标记失败不改本地状态', async () => {
    const api = makeApi({
      listMessages: vi.fn(() => Promise.resolve([msg('a')])),
      markMessageRead: vi.fn(() => Promise.reject(new Error('x'))),
    })
    const store = useMessageStore()
    await store.reload(api)
    await store.refreshUnread(api)

    await expect(store.markRead(api, 'a')).rejects.toThrow()
    expect(store.items[0]?.isRead).toBe(false)
    expect(store.unread).toBe(3)
  })

  it('全部已读：本地先清零，随后以服务端为准重读列表与未读数', async () => {
    const listMessages = vi
      .fn()
      .mockResolvedValueOnce([msg('a'), msg('b')])
      .mockResolvedValueOnce([msg('late'), msg('a', true), msg('b', true)])
    const getUnreadMessageCount = vi
      .fn()
      .mockResolvedValueOnce({ count: 2 })
      .mockResolvedValueOnce({ count: 1 })
    const api = makeApi({ listMessages, getUnreadMessageCount })
    const store = useMessageStore()
    await store.reload(api)
    await store.refreshUnread(api)

    await store.markAllRead(api)
    expect(api.markAllMessagesRead).toHaveBeenCalled()
    expect(store.items.map((m) => [m.id, m.isRead])).toEqual([
      ['late', false],
      ['a', true],
      ['b', true],
    ])
    expect(store.unread).toBe(1)
  })

  it('全部已读后重读失败不算操作失败', async () => {
    const api = makeApi({
      listMessages: vi
        .fn()
        .mockResolvedValueOnce([msg('a')])
        .mockRejectedValue(new Error('x')),
      getUnreadMessageCount: vi.fn(() => Promise.reject(new Error('x'))),
    })
    const store = useMessageStore()
    await store.reload(api)
    await expect(store.markAllRead(api)).resolves.toBeUndefined()
    expect(store.unread).toBe(0)
  })

  it('已读操作使在途的未读数请求失效', async () => {
    let resolve!: (v: { count: number }) => void
    const api = makeApi({
      listMessages: vi.fn(() => Promise.resolve([msg('a')])),
      getUnreadMessageCount: vi
        .fn()
        .mockImplementationOnce(() => new Promise<{ count: number }>((r) => (resolve = r)))
        .mockResolvedValue({ count: 0 }),
    })
    const store = useMessageStore()
    await store.reload(api)
    const refreshing = store.refreshUnread(api)
    await store.markRead(api, 'a')
    resolve({ count: 1 })
    await refreshing
    expect(store.unread).toBe(0)
  })

  it('实时推送：新消息置顶、未读数取服务端值、重复推送不重复插入', () => {
    const store = useMessageStore()
    store.receive({ notification: msg('n1'), unreadCount: 5 })
    store.receive({ notification: msg('n2'), unreadCount: 6 })
    store.receive({ notification: msg('n2'), unreadCount: 6 })

    expect(store.items.map((m) => m.id)).toEqual(['n2', 'n1'])
    expect(store.unread).toBe(6)
  })

  it('连点同一条只请求一次，未读数只减一', async () => {
    const api = makeApi({
      listMessages: vi.fn(() => Promise.resolve([msg('a'), msg('b')])),
      getUnreadMessageCount: vi.fn(() => Promise.resolve({ count: 2 })),
    })
    const store = useMessageStore()
    await store.reload(api)
    store.receive({ notification: msg('c'), unreadCount: 3 })

    await Promise.all([store.markRead(api, 'a'), store.markRead(api, 'a')])
    expect(api.markMessageRead).toHaveBeenCalledTimes(1)
    await vi.waitFor(() => expect(store.unread).toBe(2))
  })

  it('列表请求在途时收到的推送不会被响应覆盖', async () => {
    let resolve!: (v: NotificationDto[]) => void
    const api = makeApi({
      listMessages: vi.fn(() => new Promise<NotificationDto[]>((r) => (resolve = r))),
    })
    const store = useMessageStore()
    const loading = store.reload(api)
    store.receive({ notification: msg('new'), unreadCount: 2 })
    resolve([msg('old')])
    await loading

    expect(store.items.map((m) => m.id)).toEqual(['new', 'old'])
  })

  it('推送使列表超出上限被截断时，恢复可继续加载', async () => {
    const page = Array.from({ length: 200 }, (_, i) => msg(`m${i}`))
    const api = makeApi({
      listMessages: vi.fn(() => Promise.resolve(page.slice(0, 5))),
    })
    const store = useMessageStore()
    await store.reload(api)
    store.items = page
    expect(store.finished).toBe(true)

    store.receive({ notification: msg('new'), unreadCount: 1 })
    expect(store.items).toHaveLength(200)
    expect(store.finished).toBe(false)
  })

  it('未读数请求在途时收到推送，旧快照不覆盖推送的未读数', async () => {
    let resolve!: (v: { count: number }) => void
    const api = makeApi({
      getUnreadMessageCount: vi.fn(() => new Promise<{ count: number }>((r) => (resolve = r))),
    })
    const store = useMessageStore()
    const refreshing = store.refreshUnread(api)
    store.receive({ notification: msg('n'), unreadCount: 5 })
    resolve({ count: 4 })
    await refreshing
    expect(store.unread).toBe(5)
  })

  it('列表请求在途时已标记已读的消息，不被旧响应改回未读', async () => {
    let resolve!: (v: NotificationDto[]) => void
    const api = makeApi({
      listMessages: vi
        .fn()
        .mockResolvedValueOnce([msg('a'), msg('b')])
        .mockImplementationOnce(() => new Promise<NotificationDto[]>((r) => (resolve = r))),
    })
    const store = useMessageStore()
    await store.reload(api)
    const reloading = store.reload(api)
    await store.markRead(api, 'a')
    resolve([msg('a'), msg('b')])
    await reloading

    expect(store.items.find((m) => m.id === 'a')?.isRead).toBe(true)
    expect(store.items.find((m) => m.id === 'b')?.isRead).toBe(false)
  })

  it('未读筛选下读完可见的一页而服务端还有未读时，自动取下一页', async () => {
    const first = Array.from({ length: MESSAGE_PAGE_SIZE }, (_, i) => msg(`m${i}`))
    const listMessages = vi
      .fn()
      .mockResolvedValueOnce(first.slice(0, 1).concat(first.slice(1)))
      .mockResolvedValueOnce([msg('next')])
    const api = makeApi({ listMessages })
    const store = useMessageStore()
    store.setFilter('unread')
    await store.reload(api)
    store.items = [first[0]!]

    await store.markRead(api, 'm0')
    expect(store.items.map((m) => m.id)).toEqual(['next'])
  })

  it('加载更早一页期间收到推送，不截断已加载的尾部', async () => {
    const page = Array.from({ length: 200 }, (_, i) => msg(`m${i}`))
    let resolve!: (v: NotificationDto[]) => void
    const api = makeApi({
      listMessages: vi.fn(() => new Promise<NotificationDto[]>((r) => (resolve = r))),
    })
    const store = useMessageStore()
    store.items = page
    const more = store.loadMore(api)
    store.receive({ notification: msg('new'), unreadCount: 1 })
    expect(store.items).toHaveLength(201)
    expect(store.items[200]?.id).toBe('m199')
    resolve([msg('older')])
    await more
    expect(store.items[201]?.id).toBe('older')
  })

  it('列表请求在途时收到多条推送，并回后仍是新的在前', async () => {
    let resolve!: (v: NotificationDto[]) => void
    const api = makeApi({
      listMessages: vi.fn(() => new Promise<NotificationDto[]>((r) => (resolve = r))),
    })
    const store = useMessageStore()
    const loading = store.reload(api)
    store.receive({ notification: msg('n1'), unreadCount: 1 })
    store.receive({ notification: msg('n2'), unreadCount: 2 })
    resolve([msg('old')])
    await loading
    expect(store.items.map((m) => m.id)).toEqual(['n2', 'n1', 'old'])
  })

  it('单条已读：本地先减一，随后以服务端未读数为准', async () => {
    const api = makeApi({
      listMessages: vi.fn(() => Promise.resolve([msg('a'), msg('b')])),
      getUnreadMessageCount: vi
        .fn()
        .mockResolvedValueOnce({ count: 2 })
        .mockResolvedValueOnce({ count: 2 }),
    })
    const store = useMessageStore()
    await store.reload(api)
    await store.refreshUnread(api)

    // 服务端校准后的数字（期间又来了一条新消息）覆盖本地估算
    await store.markRead(api, 'a')
    await vi.waitFor(() => expect(store.unread).toBe(2))
  })

  it('全部已读请求在途时发生重置，返回后不改新账号的状态', async () => {
    let resolve!: () => void
    const api = makeApi({
      markAllMessagesRead: vi.fn(() => new Promise<void>((r) => (resolve = r))),
    })
    const store = useMessageStore()
    const marking = store.markAllRead(api)
    store.reset()
    store.receive({ notification: msg('b-new'), unreadCount: 1 })
    resolve()
    await marking
    expect(store.items[0]?.isRead).toBe(false)
    expect(store.unread).toBe(1)
  })

  it('已读的消息已不在当前列表（被第一页替换）时，仍以服务端校准未读数', async () => {
    const api = makeApi({
      listMessages: vi.fn(() => Promise.resolve([msg('first')])),
      getUnreadMessageCount: vi.fn(() => Promise.resolve({ count: 4 })),
    })
    const store = useMessageStore()
    await store.reload(api)
    store.unread = 5

    await store.markRead(api, 'gone')
    expect(api.markMessageRead).not.toHaveBeenCalled()
    // 不在列表里的 id 本就不会发请求；在途期间被替换的场景：先在列表里，请求期间列表被换掉
    let resolve!: () => void
    const api2 = makeApi({
      listMessages: vi.fn(() => Promise.resolve([msg('x'), msg('y')])),
      markMessageRead: vi.fn(() => new Promise<void>((r) => (resolve = r))),
      getUnreadMessageCount: vi.fn(() => Promise.resolve({ count: 1 })),
    })
    await store.reload(api2)
    const reading = store.markRead(api2, 'y')
    store.items = [msg('x')]
    resolve()
    await reading
    await vi.waitFor(() => expect(store.unread).toBe(1))
  })

  it('reset 使在途的未读数请求失效', async () => {
    let resolve!: (v: { count: number }) => void
    const api = makeApi({
      getUnreadMessageCount: vi.fn(() => new Promise<{ count: number }>((r) => (resolve = r))),
    })
    const store = useMessageStore()
    const refreshing = store.refreshUnread(api)
    store.reset()
    resolve({ count: 9 })
    await refreshing
    expect(store.unread).toBe(0)
  })

  it('reset 清空全部状态', () => {
    const store = useMessageStore()
    store.receive({ notification: msg('n1'), unreadCount: 5 })
    store.setFilter('unread')
    store.reset()
    expect(store.items).toEqual([])
    expect(store.unread).toBe(0)
    expect(store.filter).toBe('all')
  })
})
