import type { TenantListItemDto } from '@mes/api-client'
import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus, { ElMessageBox } from 'element-plus'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS } from '@/platform/context'

import TenantsPage from './TenantsPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const tenant = (id: string, over: Partial<TenantListItemDto> = {}): TenantListItemDto => ({
  id,
  name: `企业${id}`,
  factoryCode: `F${id}`,
  factoryName: `工厂${id}`,
  adminPhone: '13800138000',
  kind: 'formal',
  userLimit: 10,
  modules: ['basedata'],
  validUntil: '2099-01-01T00:00:00Z',
  status: 'active',
  provisionStatus: 'succeeded',
  createdAt: '2026-12-01T08:00:00Z',
  graceEndsAt: '2099-01-16T00:00:00Z',
  disabledReason: null,
  ...over,
})

function mountPage(items: TenantListItemDto[]) {
  const tenants = {
    listTenants: vi.fn(() =>
      Promise.resolve({ items, total: items.length, page: 1, pageSize: 20 }),
    ),
    listAvailableModules: vi.fn(() => Promise.resolve([{ code: 'basedata', required: true }])),
    disableTenant: vi.fn(() => Promise.resolve({})),
    enableTenant: vi.fn(() => Promise.resolve({})),
    extendTenant: vi.fn(),
    createTenant: vi.fn(),
    getTenant: vi.fn(),
    retryTenantProvision: vi.fn(),
  }
  const wrapper = mount(TenantsPage, {
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: { tenants } as unknown as OpsApiClients },
    },
    attachTo: document.body,
  })
  return { wrapper, tenants }
}

describe('TenantsPage', () => {
  beforeEach(() => {
    vi.spyOn(ElMessageBox, 'confirm').mockResolvedValue('confirm' as never)
  })
  afterEach(() => {
    vi.restoreAllMocks()
    document.body.innerHTML = ''
  })

  it('加载列表并显示阶段与开通失败标记', async () => {
    const { wrapper, tenants } = mountPage([
      tenant('a'),
      tenant('b', { status: 'disabled', provisionStatus: 'failed' }),
    ])
    await flushPromises()

    expect(tenants.listTenants).toHaveBeenCalledWith(undefined, undefined, 1, 20)
    expect(wrapper.text()).toContain('企业a')
    expect(wrapper.text()).toContain(t('ui.ops.tenant.phase.valid'))
    expect(wrapper.text()).toContain(t('ui.ops.tenant.phase.disabled'))
    expect(wrapper.findAll('.tenants-page__provision')).toHaveLength(1)
  })

  it('按关键字查询时回到第一页', async () => {
    const { wrapper, tenants } = mountPage([tenant('a')])
    await flushPromises()
    await wrapper.find('.tenants-page__keyword input').setValue('  华东 ')
    await wrapper.find('.tenants-page__search').trigger('submit')
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(tenants.listTenants).toHaveBeenLastCalledWith('华东', undefined, 1, 20)
  })

  it('停用前二次确认，随后刷新列表', async () => {
    const { wrapper, tenants } = mountPage([tenant('a')])
    await flushPromises()
    await wrapper.find('.tenants-page__toggle').trigger('click')
    await flushPromises()

    expect(ElMessageBox.confirm).toHaveBeenCalled()
    expect(tenants.disableTenant).toHaveBeenCalledWith('a')
    expect(tenants.listTenants).toHaveBeenCalledTimes(2)
  })

  it('已停用的租户直接开启，不再确认', async () => {
    const { wrapper, tenants } = mountPage([tenant('a', { status: 'disabled' })])
    await flushPromises()
    await wrapper.find('.tenants-page__toggle').trigger('click')
    await flushPromises()

    expect(ElMessageBox.confirm).not.toHaveBeenCalled()
    expect(tenants.enableTenant).toHaveBeenCalledWith('a')
  })

  it('取消确认则不调用停用接口', async () => {
    vi.spyOn(ElMessageBox, 'confirm').mockRejectedValue('cancel')
    const { wrapper, tenants } = mountPage([tenant('a')])
    await flushPromises()
    await wrapper.find('.tenants-page__toggle').trigger('click')
    await flushPromises()

    expect(tenants.disableTenant).not.toHaveBeenCalled()
  })

  it('当前页被删空时回到最后一页重取', async () => {
    const { wrapper, tenants } = mountPage([tenant('a')])
    await flushPromises()
    tenants.listTenants
      .mockResolvedValueOnce({ items: [], total: 20, page: 2, pageSize: 20 })
      .mockResolvedValueOnce({ items: [tenant('z')], total: 20, page: 1, pageSize: 20 })
    ;(wrapper.vm as unknown as { page: number }).page = 2
    await wrapper.find('.tenants-page__toggle').trigger('click')
    await flushPromises()

    expect(tenants.listTenants).toHaveBeenLastCalledWith(undefined, undefined, 1, 20)
    expect(wrapper.text()).toContain('企业z')
  })
})
