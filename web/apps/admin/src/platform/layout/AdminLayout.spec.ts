import type { CurrentUser, MenuNode } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { AUTH_SESSION } from '@/platform/auth/auth-context'

import AdminLayout from './AdminLayout.vue'
import { useShellStore } from './shell.store'

const i18n = createAppI18n()
const t = i18n.global.t

const user: CurrentUser = { userId: 'u1', tenantId: 't1', phone: '13800138000' }
const menus: MenuNode[] = [
  {
    code: 'basedata.root',
    titleKey: 'menu.basedata.root',
    route: null,
    children: [
      {
        code: 'basedata.pending_demo',
        titleKey: 'menu.basedata.pending_demo',
        route: '/m',
        children: [],
      },
    ],
  },
]

function setup(overrides: { getCurrentUser?: () => Promise<CurrentUser> } = {}) {
  const pinia = createPinia()
  setActivePinia(pinia)
  const api = {
    auth: { getCurrentUser: vi.fn(overrides.getCurrentUser ?? (() => Promise.resolve(user))) },
    kernel: {
      listMenus: vi.fn(() => Promise.resolve(menus)),
      getMyPermissions: vi.fn(() => Promise.resolve({ isAdmin: false, codes: ['a.b.c'] })),
    },
  }
  const session = {
    isAuthenticated: vi.fn(() => true),
    signIn: vi.fn(() => Promise.resolve()),
    signOut: vi.fn(() => Promise.resolve()),
  }
  const blank = { render: () => null }
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      // 布局直接挂载，路由只提供被渲染的子页面
      { path: '/login', name: 'login', component: blank },
      { path: '/', component: blank },
      { path: '/dev/kernel/schema_form', component: blank },
      { path: '/m', component: blank },
    ],
  })
  return { pinia, api, session, router }
}

async function mountLayout(ctx: ReturnType<typeof setup>) {
  await ctx.router.push('/')
  const wrapper = mount(AdminLayout, {
    global: {
      plugins: [ElementPlus, i18n, ctx.router, ctx.pinia],
      provide: {
        [AUTH_SESSION]: ctx.session,
        [API_CLIENTS]: ctx.api as unknown as ApiClients,
      },
    },
    attachTo: document.body,
  })
  await flushPromises()
  return wrapper
}

describe('AdminLayout', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
  })
  afterEach(() => {
    document.body.innerHTML = ''
  })

  it('标题来自资源键', async () => {
    const wrapper = await mountLayout(setup())
    expect(wrapper.find('.admin-layout__title').text()).toBe(t('common.app.admin_title'))
  })

  it('加载当前用户并显示打码手机号', async () => {
    const ctx = setup()
    const wrapper = await mountLayout(ctx)

    expect(ctx.api.auth.getCurrentUser).toHaveBeenCalledTimes(1)
    expect(wrapper.find('.user-menu__name').text()).toBe('138****8000')
  })

  it('菜单含工作台、后端菜单与开发页', async () => {
    const wrapper = await mountLayout(setup())
    const text = wrapper.find('.side-menu').text()

    expect(text).toContain(t('common.nav.home'))
    // 有文案的菜单显示文案；缺文案的退回显示代码
    expect(text).toContain(t('menu.basedata.root'))
    expect(text).toContain('basedata.pending_demo')
    expect(text).toContain(t('common.nav.dev_pages'))
  })

  it('加载失败时提示，重试成功后消失', async () => {
    const ctx = setup({ getCurrentUser: () => Promise.reject(new TypeError('network')) })
    const wrapper = await mountLayout(ctx)

    expect(wrapper.find('.admin-layout__menu-error').text()).toContain(
      t('common.nav.menu_load_failed'),
    )

    ctx.api.auth.getCurrentUser.mockResolvedValueOnce(user)
    await wrapper.find('.admin-layout__menu-error button').trigger('click')
    await flushPromises()

    expect(wrapper.find('.admin-layout__menu-error').exists()).toBe(false)
  })

  it('退出登录：吊销会话、清空外壳数据并回到登录页', async () => {
    const ctx = setup()
    const wrapper = await mountLayout(ctx)

    await wrapper.findComponent({ name: 'UserMenu' }).vm.$emit('logout')
    await flushPromises()

    expect(ctx.session.signOut).toHaveBeenCalledTimes(1)
    expect(useShellStore().user).toBeNull()
    expect(ctx.router.currentRoute.value.name).toBe('login')
  })
})
