import { describe, expect, it, vi } from 'vitest'
import { createMemoryHistory } from 'vue-router'

// 守卫测试不关心页面内容；真实页面会拉进整个 Element Plus，冷启动时可能超过用例超时
vi.mock('@/pages/LoginPage.vue', () => ({ default: { render: () => null } }))
vi.mock('@/pages/OpsLayout.vue', () => ({ default: { render: () => null } }))
vi.mock('@/pages/HomePage.vue', () => ({ default: { render: () => null } }))
vi.mock('@/pages/accounts/AccountsPage.vue', () => ({ default: { render: () => null } }))

import { createAppRouter, safeRedirect } from './index'

function setup(options: { authenticated?: boolean; superAdmin?: boolean | null } = {}) {
  let authenticated = options.authenticated ?? true
  const expired: (() => void)[] = []
  const shell = {
    load: vi.fn(() =>
      Promise.resolve(options.superAdmin === undefined ? false : options.superAdmin),
    ),
    reset: vi.fn(),
  }
  const router = createAppRouter(
    {
      isAuthenticated: () => authenticated,
      onExpired: (listener) => {
        expired.push(listener)
        return () => undefined
      },
    },
    shell,
    createMemoryHistory(),
  )
  return {
    router,
    shell,
    expire: () => {
      authenticated = false
      expired.forEach((listener) => listener())
    },
  }
}

describe('safeRedirect', () => {
  it.each([
    ['/accounts', '/accounts'],
    ['//evil.example', '/'],
    ['/\\evil.example', '/'],
    ['https://evil.example', '/'],
    [undefined, '/'],
    [['/accounts', '/x'], '/accounts'],
  ])('%j → %s', (input, expected) => {
    expect(safeRedirect(input)).toBe(expected)
  })
})

describe('运营后台路由守卫', () => {
  it('未登录访问受保护页面时去登录页并带回跳', async () => {
    const { router } = setup({ authenticated: false })
    await router.push('/accounts')
    expect(router.currentRoute.value.name).toBe('login')
    expect(router.currentRoute.value.query.redirect).toBe('/accounts')
  })

  it('未登录访问首页时登录页不带回跳', async () => {
    const { router } = setup({ authenticated: false })
    await router.push('/')
    expect(router.currentRoute.value.name).toBe('login')
    expect(router.currentRoute.value.query.redirect).toBeUndefined()
  })

  it('已登录访问登录页时回到回跳地址', async () => {
    const { router } = setup({ superAdmin: true })
    await router.push('/login?redirect=/accounts')
    expect(router.currentRoute.value.name).toBe('accounts')
  })

  it('超级管理员可进入账号管理', async () => {
    const { router } = setup({ superAdmin: true })
    await router.push('/accounts')
    expect(router.currentRoute.value.name).toBe('accounts')
  })

  it('运营人员进入账号管理时回到首页', async () => {
    const { router } = setup({ superAdmin: false })
    await router.push('/accounts')
    expect(router.currentRoute.value.name).toBe('home')
  })

  it('账号信息加载失败时放行，由页面提示重试', async () => {
    const { router } = setup({ superAdmin: null })
    await router.push('/accounts')
    expect(router.currentRoute.value.name).toBe('accounts')
  })

  it('未知路径回首页', async () => {
    const { router } = setup()
    await router.push('/nowhere')
    expect(router.currentRoute.value.name).toBe('home')
  })

  it('会话失效时清空外壳数据并回登录页', async () => {
    const { router, shell, expire } = setup()
    await router.push('/')
    expire()
    await vi.waitFor(() => expect(router.currentRoute.value.name).toBe('login'))
    expect(shell.reset).toHaveBeenCalled()
  })
})
