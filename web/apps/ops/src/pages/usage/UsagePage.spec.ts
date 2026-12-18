import type { TenantUsageDto, TenantUsageOverviewItemDto } from '@mes/api-client'
import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it, vi } from 'vitest'

import { API_CLIENTS } from '@/platform/context'

import UsagePage from './UsagePage.vue'

const i18n = createAppI18n()

const rows: TenantUsageOverviewItemDto[] = [
  { tenantId: 't1', tenantName: '企业甲', smsCount: 12, storageBytes: 1536, attachmentCount: 3 },
]
const trend: TenantUsageDto = {
  tenantId: 't1',
  from: '2026-11-19',
  to: '2026-12-18',
  smsTotal: 12,
  days: [
    { date: '2026-12-17', smsCount: 5, storageBytes: 1024, attachmentCount: 2 },
    { date: '2026-12-18', smsCount: 7, storageBytes: 1536, attachmentCount: 3 },
  ],
}

function mountPage(overview = vi.fn(() => Promise.resolve(rows))) {
  const tenants = {
    getTenantUsageOverview: overview,
    getTenantUsage: vi.fn(() => Promise.resolve(trend)),
  }
  const wrapper = mount(UsagePage, {
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: { tenants } as unknown as OpsApiClients },
    },
    attachTo: document.body,
  })
  return { wrapper, tenants }
}

describe('UsagePage', () => {
  it('进入页面按当月加载概览并格式化存储', async () => {
    const { wrapper, tenants } = mountPage()
    await flushPromises()
    const now = new Date()
    expect(tenants.getTenantUsageOverview).toHaveBeenCalledWith(
      now.getFullYear(),
      now.getMonth() + 1,
    )
    expect(wrapper.text()).toContain('企业甲')
    expect(wrapper.text()).toContain('1.50 KB')
    wrapper.unmount()
  })

  it('点击查看趋势按租户加载最近 30 天并列出每日数据', async () => {
    const { wrapper, tenants } = mountPage()
    await flushPromises()
    await wrapper.find('.usage-page__trend').trigger('click')
    await flushPromises()
    expect(tenants.getTenantUsage).toHaveBeenCalledTimes(1)
    const [id, from, to] = tenants.getTenantUsage.mock.calls[0] as unknown as [
      string,
      string,
      string,
    ]
    expect(id).toBe('t1')
    expect(from < to).toBe(true)
    expect(document.body.textContent).toContain('2026-12-18')
    wrapper.unmount()
  })

  it('加载失败显示重试，重试后成功', async () => {
    const overview = vi.fn().mockRejectedValueOnce(new Error('boom')).mockResolvedValue(rows)
    const { wrapper } = mountPage(overview)
    await flushPromises()
    const retry = wrapper
      .findAll('button')
      .find((b) => b.text() === i18n.global.t('common.action.retry'))
    expect(retry).toBeDefined()
    await retry!.trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain('企业甲')
    wrapper.unmount()
  })
})
