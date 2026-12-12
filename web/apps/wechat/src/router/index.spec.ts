import { createMemoryHistory } from 'vue-router'
import { describe, expect, it } from 'vitest'

import { createAppRouter, safeRedirect } from './index'

function setup(authenticated: boolean) {
  let expired: () => void = () => undefined
  const state = { authenticated }
  const router = createAppRouter(
    {
      isAuthenticated: () => state.authenticated,
      onExpired: (listener) => {
        expired = listener
        return () => undefined
      },
    },
    createMemoryHistory(),
  )
  return { router, state, expire: () => expired() }
}

describe('微信端路由', () => {
  it('未登录进入受保护页面 → 登录页并带回跳地址', async () => {
    const { router } = setup(false)
    await router.push('/mine')
    expect(router.currentRoute.value.name).toBe('login')
    expect(router.currentRoute.value.query.redirect).toBe('/mine')
  })

  it('已登录可进首页，访问登录页被带回', async () => {
    const { router } = setup(true)
    await router.push('/')
    expect(router.currentRoute.value.name).toBe('home')
    await router.push('/login?redirect=/mine')
    expect(router.currentRoute.value.path).toBe('/mine')
  })

  it('使用中会话失效 → 登录页', async () => {
    const { router, state, expire } = setup(true)
    await router.push('/mine')
    state.authenticated = false
    expire()
    await new Promise((resolve) => setTimeout(resolve, 0))
    expect(router.currentRoute.value.name).toBe('login')
  })

  it('回跳地址只接受站内路径', () => {
    expect(safeRedirect('/mine')).toBe('/mine')
    expect(safeRedirect('//evil.example')).toBe('/')
    expect(safeRedirect('https://evil.example')).toBe('/')
  })
})
