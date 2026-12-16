import type { NotificationDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { AUTH_SESSION } from '@/platform/auth/auth-context'

import { useShellStore } from '@/platform/layout/shell.store'

import MessageBell from './MessageBell.vue'
import { MESSAGE_HUB_FACTORY, type MessageHubFactory, type MessageHubHandlers } from './message-hub'

const i18n = createAppI18n()

const todo: NotificationDto = {
  id: 'm1',
  titleKey: 'ui.kernel.notification.approval_todo.title',
  bodyKey: 'ui.kernel.notification.approval_todo.body',
  args: { record: 'PO-001' },
  category: 'approval',
  objectCode: 'purchase_order',
  recordId: 'r1',
  createdAt: '2026-12-16T08:00:00Z',
  isRead: false,
}

function setup() {
  setActivePinia(createPinia())
  const kernel = {
    listMessages: vi.fn(() => Promise.resolve([todo])),
    getUnreadMessageCount: vi.fn(() => Promise.resolve({ count: 1 })),
    markMessageRead: vi.fn(() => Promise.resolve()),
    markAllMessagesRead: vi.fn(() => Promise.resolve()),
  }
  let handlers: MessageHubHandlers | undefined
  const hub = { start: vi.fn(() => Promise.resolve()), stop: vi.fn(() => Promise.resolve()) }
  const factory: MessageHubFactory = (h) => {
    handlers = h
    return hub
  }
  const blank = { render: () => null }
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', component: blank },
      { path: '/kernel/approval-center', component: blank },
    ],
  })
  return { kernel, hub, router, handlers: () => handlers!, factory }
}

async function mountBell(ctx: ReturnType<typeof setup>) {
  await ctx.router.push('/')
  const wrapper = mount(MessageBell, {
    global: {
      plugins: [ElementPlus, i18n, ctx.router],
      provide: {
        [AUTH_SESSION]: {},
        [API_CLIENTS]: { kernel: ctx.kernel } as unknown as ApiClients,
        [MESSAGE_HUB_FACTORY as symbol]: ctx.factory,
      },
    },
    attachTo: document.body,
  })
  await flushPromises()
  return wrapper
}

describe('MessageBell', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
  })
  afterEach(() => vi.restoreAllMocks())

  it('显示未读数，连接推送；卸载时关闭连接', async () => {
    const ctx = setup()
    const wrapper = await mountBell(ctx)

    expect(wrapper.find('.el-badge__content').text()).toBe('1')
    expect(ctx.hub.start).toHaveBeenCalled()
    wrapper.unmount()
    expect(ctx.hub.stop).toHaveBeenCalled()
  })

  it('实时推送更新未读数', async () => {
    const ctx = setup()
    const wrapper = await mountBell(ctx)

    ctx.handlers().onPush({ notification: { ...todo, id: 'm2' }, unreadCount: 7 })
    await flushPromises()
    expect(wrapper.find('.el-badge__content').text()).toBe('7')
    wrapper.unmount()
  })

  it('重连后重读未读数', async () => {
    const ctx = setup()
    const wrapper = await mountBell(ctx)
    ctx.kernel.getUnreadMessageCount.mockResolvedValueOnce({ count: 4 })

    ctx.handlers().onConnected()
    await flushPromises()
    expect(wrapper.find('.el-badge__content').text()).toBe('4')
    wrapper.unmount()
  })

  it('打开抽屉显示消息；点击标记已读并跳转到关联页面', async () => {
    const ctx = setup()
    const wrapper = await mountBell(ctx)

    await wrapper.find('.message-bell__button').trigger('click')
    await flushPromises()
    const item = document.querySelector<HTMLElement>('.message-bell__item')
    expect(item?.textContent).toContain('待您审批')
    expect(item?.textContent).toContain('PO-001')

    item?.click()
    await flushPromises()
    expect(ctx.kernel.markMessageRead).toHaveBeenCalledWith('m1')
    expect(ctx.router.currentRoute.value.path).toBe('/kernel/approval-center')
    wrapper.unmount()
  })

  it('已经在目标页时点击消息，内容区重新挂载以刷新', async () => {
    const ctx = setup()
    const wrapper = await mountBell(ctx)
    await ctx.router.push('/kernel/approval-center')
    const shell = useShellStore()
    const before = shell.viewNonce

    await wrapper.find('.message-bell__button').trigger('click')
    await flushPromises()
    document.querySelector<HTMLElement>('.message-bell__item')?.click()
    await flushPromises()

    expect(shell.viewNonce).toBe(before + 1)
    expect(ctx.router.currentRoute.value.path).toBe('/kernel/approval-center')
    wrapper.unmount()
  })

  it('全部已读', async () => {
    const ctx = setup()
    const wrapper = await mountBell(ctx)
    await wrapper.find('.message-bell__button').trigger('click')
    await flushPromises()

    // 服务端执行后，重读的未读数与列表都是已读状态
    ctx.kernel.getUnreadMessageCount.mockResolvedValue({ count: 0 })
    ctx.kernel.listMessages.mockResolvedValue([{ ...todo, isRead: true }])
    document.querySelector<HTMLElement>('.message-bell__read-all')?.click()
    await flushPromises()
    expect(ctx.kernel.markAllMessagesRead).toHaveBeenCalled()
    expect(wrapper.find('.el-badge__content').exists()).toBe(false)
    wrapper.unmount()
  })
})
