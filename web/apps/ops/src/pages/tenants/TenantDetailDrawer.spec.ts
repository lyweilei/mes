import type { TenantDto } from '@mes/api-client'
import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { nextTick } from 'vue'

import { API_CLIENTS } from '@/platform/context'

import TenantDetailDrawer from './TenantDetailDrawer.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const dto = (id: string, over: Partial<TenantDto> = {}): TenantDto => ({
  id,
  name: `企业${id}`,
  factoryCode: `F${id}`,
  factoryName: `工厂${id}`,
  businessLicenseName: null,
  creditCode: null,
  contactName: null,
  contactPhone: null,
  adminPhone: '13800138000',
  kind: 'formal',
  userLimit: 10,
  modules: ['basedata'],
  configPackageCode: null,
  validFrom: '2026-12-01T00:00:00Z',
  validUntil: '2099-01-01T00:00:00Z',
  status: 'active',
  provisionStatus: 'succeeded',
  provisionError: null,
  provisionedAt: null,
  createdAt: '2026-12-01T00:00:00Z',
  steps: [],
  graceEndsAt: '2099-01-16T00:00:00Z',
  disabledAt: null,
  disabledReason: null,
  features: [],
  ...over,
})

describe('TenantDetailDrawer', () => {
  afterEach(() => {
    document.body.innerHTML = ''
  })

  it('切换租户后，较早发出的响应不覆盖当前租户', async () => {
    let resolveA: (v: TenantDto) => void = () => {}
    const getTenant = vi.fn((id: string) =>
      id === 'a' ? new Promise<TenantDto>((r) => (resolveA = r)) : Promise.resolve(dto('b')),
    )
    const wrapper = mount(TenantDetailDrawer, {
      props: { modelValue: true, tenantId: 'a' },
      global: {
        plugins: [ElementPlus, i18n],
        provide: { [API_CLIENTS]: { tenants: { getTenant } } as unknown as OpsApiClients },
      },
      attachTo: document.body,
    })
    await flushPromises()
    await wrapper.setProps({ modelValue: false })
    await wrapper.setProps({ modelValue: true, tenantId: 'b' })
    await flushPromises()
    resolveA(dto('a'))
    await flushPromises()
    await nextTick()

    expect(document.body.textContent).toContain('企业b')
    expect(document.body.textContent).not.toContain('企业a')
  })

  it('开通未完成（待开通 / 开通中）也提供重试入口', async () => {
    const getTenant = vi.fn(() => Promise.resolve(dto('a', { provisionStatus: 'running' })))
    mount(TenantDetailDrawer, {
      props: { modelValue: true, tenantId: 'a' },
      global: {
        plugins: [ElementPlus, i18n],
        provide: { [API_CLIENTS]: { tenants: { getTenant } } as unknown as OpsApiClients },
      },
      attachTo: document.body,
    })
    await flushPromises()

    expect(document.body.textContent).toContain(t('ui.ops.tenant.action.retry_provision'))
  })
})
