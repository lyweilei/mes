import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import Vant from 'vant'
import { describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import { API_CLIENTS, AUTH_SESSION } from '@/platform/context'
import AppRoot from '@/app/AppRoot.vue'

import MinePage from './MinePage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

describe('MinePage', () => {
  it('显示打码手机号，退出登录后回登录页', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const api = {
      auth: {
        getCurrentUser: vi.fn(() =>
          Promise.resolve({ userId: 'u', tenantId: 't', phone: '13800138000' }),
        ),
      },
      kernel: { getMyPermissions: vi.fn(() => Promise.resolve({ isAdmin: false, codes: [] })) },
    }
    const session = {
      isAuthenticated: () => true,
      signIn: vi.fn(),
      signOut: vi.fn(() => Promise.resolve()),
    }
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: '/', component: MinePage },
        { path: '/login', name: 'login', component: { template: '<div />' } },
      ],
    })
    await router.push('/')
    const wrapper = mount(MinePage, {
      global: {
        plugins: [Vant, i18n, pinia, router],
        provide: { [API_CLIENTS as symbol]: api, [AUTH_SESSION as symbol]: session },
      },
    })
    await flushPromises()
    expect(wrapper.text()).toContain('138****8000')
    await wrapper.find('button').trigger('click')
    await flushPromises()
    expect(session.signOut).toHaveBeenCalled()
    expect(router.currentRoute.value.name).toBe('login')
  })
})

describe('AppRoot', () => {
  it('非微信环境（生产）显示「请在微信中打开」', () => {
    vi.stubEnv('DEV', false)
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [{ path: '/', component: { template: '<div />' } }],
    })
    const wrapper = mount(AppRoot, { global: { plugins: [Vant, i18n, router] } })
    expect(wrapper.text()).toContain(t('ui.wechat.open_in_wechat'))
    vi.unstubAllEnvs()
  })
})
