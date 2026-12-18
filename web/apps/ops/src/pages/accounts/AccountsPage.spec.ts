import type { OperatorAccountDto } from '@mes/api-client'
import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus, { ElMessageBox } from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS } from '@/platform/context'
import { useShellStore } from '@/platform/shell.store'

import AccountsPage from './AccountsPage.vue'
import { maskPhone } from './account-display'

const i18n = createAppI18n()
const t = i18n.global.t

const account = (id: string, over: Partial<OperatorAccountDto> = {}): OperatorAccountDto => ({
  id,
  phone: '13800138000',
  name: `账号${id}`,
  role: 'operator',
  isEnabled: true,
  createdAt: '2026-12-01T08:00:00Z',
  updatedAt: '2026-12-01T08:00:00Z',
  ...over,
})

function mountPage(items: OperatorAccountDto[]) {
  const pinia = createPinia()
  setActivePinia(pinia)
  useShellStore().operator = account('me', { role: 'super_admin', name: '我自己' })
  const accounts = {
    listOperatorAccounts: vi.fn(() =>
      Promise.resolve({ items, total: items.length, page: 1, pageSize: 20 }),
    ),
    createOperatorAccount: vi.fn(),
    disableOperatorAccount: vi.fn((id: string) =>
      Promise.resolve(account(id, { isEnabled: false })),
    ),
    enableOperatorAccount: vi.fn((id: string) => Promise.resolve(account(id, { isEnabled: true }))),
  }
  const wrapper = mount(AccountsPage, {
    global: {
      plugins: [ElementPlus, i18n, pinia],
      provide: { [API_CLIENTS]: { accounts } as unknown as OpsApiClients },
    },
    attachTo: document.body,
  })
  return { wrapper, accounts }
}

describe('AccountsPage', () => {
  beforeEach(() => {
    vi.spyOn(ElMessageBox, 'confirm').mockResolvedValue('confirm' as never)
  })
  afterEach(() => {
    vi.restoreAllMocks()
    document.body.innerHTML = ''
  })

  it('列出账号，手机号打码，自己没有停用入口', async () => {
    const { wrapper, accounts } = mountPage([account('me', { name: '我自己' }), account('a')])
    await flushPromises()

    expect(accounts.listOperatorAccounts).toHaveBeenCalledWith(1, 20)
    expect(wrapper.text()).toContain(maskPhone('13800138000'))
    expect(wrapper.text()).not.toContain('13800138000')
    expect(wrapper.text()).toContain(t('ui.ops.account.role.operator'))
    // 两行里只有对方一行有操作按钮
    expect(wrapper.findAll('.accounts-page__toggle')).toHaveLength(1)
  })

  it('停用前二次确认，成功后更新该行状态', async () => {
    const { wrapper, accounts } = mountPage([account('a')])
    await flushPromises()
    await wrapper.find('.accounts-page__toggle').trigger('click')
    await flushPromises()

    expect(ElMessageBox.confirm).toHaveBeenCalled()
    expect(accounts.disableOperatorAccount).toHaveBeenCalledWith('a')
    expect(wrapper.text()).toContain(t('ui.ops.account.status.disabled'))
    expect(wrapper.find('.accounts-page__toggle').text()).toBe(t('ui.ops.account.action.enable'))
  })

  it('取消确认时不停用', async () => {
    vi.spyOn(ElMessageBox, 'confirm').mockRejectedValue('cancel')
    const { wrapper, accounts } = mountPage([account('a')])
    await flushPromises()
    await wrapper.find('.accounts-page__toggle').trigger('click')
    await flushPromises()

    expect(accounts.disableOperatorAccount).not.toHaveBeenCalled()
  })

  it('已停用的账号可直接启用，不需要确认', async () => {
    const { wrapper, accounts } = mountPage([account('a', { isEnabled: false })])
    await flushPromises()
    await wrapper.find('.accounts-page__toggle').trigger('click')
    await flushPromises()

    expect(ElMessageBox.confirm).not.toHaveBeenCalled()
    expect(accounts.enableOperatorAccount).toHaveBeenCalledWith('a')
  })

  it('列表加载失败时显示重试，点击后重新加载', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const accounts = {
      listOperatorAccounts: vi
        .fn()
        .mockRejectedValueOnce(new TypeError('failed'))
        .mockResolvedValue({ items: [account('a')], total: 1, page: 1, pageSize: 20 }),
    }
    const wrapper = mount(AccountsPage, {
      global: {
        plugins: [ElementPlus, i18n, pinia],
        provide: { [API_CLIENTS]: { accounts } as unknown as OpsApiClients },
      },
    })
    await flushPromises()
    await wrapper.find('.accounts-page__retry button').trigger('click')
    await flushPromises()

    expect(accounts.listOperatorAccounts).toHaveBeenCalledTimes(2)
    expect(wrapper.find('.accounts-page__retry').exists()).toBe(false)
    expect(wrapper.text()).toContain('账号a')
  })

  it('连续翻页时较早发出的请求后返回，不覆盖最新结果', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const resolvers = new Map<number, (v: unknown) => void>()
    const accounts = {
      listOperatorAccounts: vi.fn(
        (p: number) => new Promise((resolve) => resolvers.set(p, resolve)),
      ),
    }
    const wrapper = mount(AccountsPage, {
      global: {
        plugins: [ElementPlus, i18n, pinia],
        provide: { [API_CLIENTS]: { accounts } as unknown as OpsApiClients },
      },
    })
    const reply = (p: number, name: string) =>
      resolvers.get(p)?.({ items: [account(name)], total: 60, page: p, pageSize: 20 })
    // 首次加载（第 1 页）完成，总数 60 让分页出现
    reply(1, 'p1')
    await flushPromises()

    const pager = wrapper.findComponent({ name: 'ElPagination' })
    pager.vm.$emit('current-change', 2)
    pager.vm.$emit('current-change', 3)
    await flushPromises()
    // 第 3 页先返回，第 2 页后返回
    reply(3, 'p3')
    await flushPromises()
    reply(2, 'p2')
    await flushPromises()

    expect(wrapper.text()).toContain('账号p3')
    expect(wrapper.text()).not.toContain('账号p2')
  })
})
