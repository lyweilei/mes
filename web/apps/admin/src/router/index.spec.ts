import { describe, expect, it, vi } from 'vitest'
import { createMemoryHistory } from 'vue-router'

import { safeRedirect, type AuthState } from './auth-guard'
import { createAppRouter, HOME_PAGE_KEY, resolvePage } from './index'

const loader = () => Promise.resolve({ default: {} })

function fakeAuth(authenticated = true) {
  const listeners: (() => void)[] = []
  const state = {
    authenticated,
    isAuthenticated: () => state.authenticated,
    onExpired: (listener: () => void) => {
      listeners.push(listener)
      return () => undefined
    },
    expire: () => {
      state.authenticated = false
      listeners.forEach((l) => l())
    },
  }
  return state satisfies AuthState
}

function router(auth: AuthState = fakeAuth(), extra: [string, typeof loader][] = []) {
  return createAppRouter(new Map([[HOME_PAGE_KEY, loader], ...extra]), auth, createMemoryHistory())
}

describe('router', () => {
  it('首页取自模块登记的页面', async () => {
    const r = router()
    await r.push('/')
    expect(r.currentRoute.value.name).toBe('home')
  })

  it('未知路径进入 404', async () => {
    const r = router()
    await r.push('/no/such/page')
    expect(r.currentRoute.value.name).toBe('not-found')
  })

  it('开发页按 <模块>.dev.<页面> 装配到 /dev/<模块>/<页面>', async () => {
    const r = router(fakeAuth(), [['kernel.dev.schema_form', loader]])
    await r.push('/dev/kernel/schema_form')
    expect(r.currentRoute.value.name).toBe('kernel.dev.schema_form')
  })

  it('页面 key 未登记时报错', () => {
    expect(() => resolvePage(new Map(), 'basedata.material.list')).toThrow(/not registered/)
  })
})

describe('登录守卫', () => {
  it('未登录访问页面进入登录页并带回跳地址', async () => {
    const r = router(fakeAuth(false))
    await r.push('/no/such/page?x=1')
    expect(r.currentRoute.value.name).toBe('login')
    expect(r.currentRoute.value.query.redirect).toBe('/no/such/page?x=1')
  })

  it('未登录访问首页进入登录页，不带回跳地址', async () => {
    const r = router(fakeAuth(false))
    await r.push('/')
    expect(r.currentRoute.value.fullPath).toBe('/login')
  })

  it('已登录访问登录页回到回跳地址', async () => {
    const r = router()
    await r.push('/login?redirect=/dev/x')
    expect(r.currentRoute.value.fullPath).toBe('/dev/x')
  })

  it('会话失效时回到登录页', async () => {
    const auth = fakeAuth()
    const r = router(auth)
    await r.push('/somewhere')
    auth.expire()
    await vi.waitFor(() => expect(r.currentRoute.value.name).toBe('login'))
    expect(r.currentRoute.value.query.redirect).toBe('/somewhere')
  })

  it('已在登录页时会话失效不再跳转', async () => {
    const auth = fakeAuth(false)
    const r = router(auth)
    await r.push('/login')
    const replace = vi.spyOn(r, 'replace')
    auth.expire()
    expect(replace).not.toHaveBeenCalled()
  })
})

describe('safeRedirect', () => {
  it.each([
    ['/a/b?c=1', '/a/b?c=1'],
    [['/a', '/b'], '/a'],
    [undefined, '/'],
    ['https://evil.example', '/'],
    ['//evil.example', '/'],
    ['/\\evil.example', '/'],
    ['relative', '/'],
  ])('%s → %s', (input, expected) => {
    expect(safeRedirect(input)).toBe(expected)
  })
})
