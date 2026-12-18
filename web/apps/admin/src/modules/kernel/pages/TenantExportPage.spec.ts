import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import TenantExportPage from './TenantExportPage.vue'

const i18n = createAppI18n()

function setup() {
  const pinia = createPinia()
  setActivePinia(pinia)
  const kernel = {
    sendTenantExportCode: vi.fn(() =>
      Promise.resolve({ resendAfterSeconds: 60, expiresInSeconds: 300 }),
    ),
    requestTenantExport: vi.fn(() => Promise.resolve({ taskId: 't-1' })),
    listJobs: vi.fn(() => Promise.resolve([])),
  }
  const wrapper = mount(TenantExportPage, {
    global: {
      plugins: [ElementPlus, i18n, pinia],
      provide: { [API_CLIENTS]: { kernel } as unknown as ApiClients },
    },
  })
  return { wrapper, kernel }
}

describe('TenantExportPage', () => {
  beforeEach(() => document.body.replaceChildren())

  it('未获取验证码时不能申请', () => {
    const { wrapper } = setup()
    expect(wrapper.find('[data-action="submit"]').attributes('disabled')).toBeDefined()
  })

  it('获取验证码后显示有效期并开始倒计时，填写验证码后可申请', async () => {
    const { wrapper, kernel } = setup()
    await wrapper.find('[data-action="send-code"]').trigger('click')
    await flushPromises()
    expect(kernel.sendTenantExportCode).toHaveBeenCalledOnce()
    expect(wrapper.find('[data-field="sent"]').text()).toContain('5 分钟')
    expect(wrapper.find('[data-action="send-code"]').text()).toContain('60 秒')

    await wrapper.find('input').setValue(' 123456 ')
    await wrapper.find('[data-action="submit"]').trigger('click')
    await flushPromises()
    expect(kernel.requestTenantExport).toHaveBeenCalledWith({ code: '123456' })
    expect(kernel.listJobs).toHaveBeenCalled()
    expect(wrapper.find('[data-field="sent"]').exists()).toBe(false)
  })
})
