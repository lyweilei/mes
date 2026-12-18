import type { OperatorAccountDto } from '@mes/api-client'
import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import { API_CLIENTS, AUTH_SESSION } from '@/platform/context'
import { useShellStore } from '@/platform/shell.store'

import OpsLayout from './OpsLayout.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const operator: OperatorAccountDto = {
  id: 'me',
  phone: '13800138000',
  name: '管理员',
  role: 'super_admin',
  isEnabled: true,
  createdAt: '2026-12-01T08:00:00Z',
  updatedAt: '2026-12-01T08:00:00Z',
}

async function mountLayout(getCurrentOperator: () => Promise<OperatorAccountDto>) {
  const pinia = createPinia()
  setActivePinia(pinia)
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: { render: () => null } },
      { path: '/accounts', name: 'accounts', component: { render: () => null } },
      { path: '/login', name: 'login', component: { render: () => null } },
    ],
  })
  await router.push('/')
  const wrapper = mount(OpsLayout, {
    global: {
      plugins: [ElementPlus, i18n, pinia, router],
      provide: {
        [AUTH_SESSION]: { isAuthenticated: () => true, signIn: vi.fn(), signOut: vi.fn() },
        [API_CLIENTS]: { auth: { getCurrentOperator } } as unknown as OpsApiClients,
      },
    },
  })
  await flushPromises()
  return wrapper
}

describe('OpsLayout', () => {
  afterEach(() => {
    document.body.innerHTML = ''
  })

  it('超级管理员能看到账号管理菜单', async () => {
    const wrapper = await mountLayout(() => Promise.resolve(operator))
    expect(wrapper.text()).toContain(t('ui.ops.nav.accounts'))
    expect(wrapper.find('.ops-layout__load-error').exists()).toBe(false)
  })

  it('加载账号失败时提示并可重试，重试成功后菜单出现', async () => {
    const load = vi
      .fn<() => Promise<OperatorAccountDto>>()
      .mockRejectedValueOnce(new TypeError('failed'))
      .mockResolvedValue(operator)
    const wrapper = await mountLayout(load)

    expect(wrapper.find('.ops-layout__load-error').text()).toContain(t('ui.ops.shell.load_failed'))
    expect(wrapper.text()).not.toContain(t('ui.ops.nav.accounts'))

    await wrapper.find('.ops-layout__retry').trigger('click')
    await flushPromises()

    expect(load).toHaveBeenCalledTimes(2)
    expect(useShellStore().status).toBe('ready')
    expect(wrapper.find('.ops-layout__load-error').exists()).toBe(false)
    expect(wrapper.text()).toContain(t('ui.ops.nav.accounts'))
  })
})
