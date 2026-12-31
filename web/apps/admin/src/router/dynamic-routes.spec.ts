import type { MenuNode } from '@mes/api-client'
import { describe, expect, it, vi } from 'vitest'
import { createMemoryHistory } from 'vue-router'

import type { AuthState } from './auth-guard'
import type { ShellBridge } from './dynamic-routes'
import { pageKeyForRoute } from './dynamic-routes'
import { createAppRouter, HOME_PAGE_KEY } from './index'

const loader = () => Promise.resolve({ default: {} })
const state = { authenticated: true }
const auth: AuthState = {
  isAuthenticated: () => state.authenticated,
  onExpired: () => () => undefined,
}

const menus: MenuNode[] = [
  {
    code: 'basedata.root',
    titleKey: 'menu.basedata.root',
    route: null,
    children: [
      { code: 'basedata.material', titleKey: 'm', route: '/basedata/material', children: [] },
      { code: 'basedata.unknown', titleKey: 'u', route: '/basedata/unknown', children: [] },
    ],
  },
]

function setup(
  load: ShellBridge['load'] = () => Promise.resolve(menus),
  printObjects: ReadonlyMap<string, string> = new Map(),
) {
  state.authenticated = true
  const shell = { load: vi.fn(load), reset: vi.fn() }
  const registry = new Map([
    [HOME_PAGE_KEY, loader],
    ['basedata.material.list', loader],
    ['basedata.material.detail', loader],
    ['basedata.not_in_menu.list', loader],
  ])
  const router = createAppRouter(registry, auth, createMemoryHistory(), shell, printObjects)
  return { router, shell }
}

describe('pageKeyForRoute', () => {
  it('两段路由页面缺省为 list；连字符转下划线；不合约定返回 null', () => {
    expect(pageKeyForRoute('/basedata/material')).toBe('basedata.material.list')
    expect(pageKeyForRoute('/basedata/material/detail')).toBe('basedata.material.detail')
    expect(pageKeyForRoute('/basedata/defect-item')).toBe('basedata.defect_item.list')
    expect(pageKeyForRoute('/basedata')).toBeNull()
    expect(pageKeyForRoute('/a/b/c/d')).toBeNull()
    expect(pageKeyForRoute('/Basedata/Material')).toBeNull()
  })
})

describe('动态路由', () => {
  it('登记了打印对象的页面，路由 meta 带 printObject（顶栏按钮据此显示）', async () => {
    const { router } = setup(undefined, new Map([['basedata.material.list', 'basedata.material']]))
    await router.push('/basedata/material')
    expect(router.currentRoute.value.meta.printObject).toBe('basedata.material')
  })

  it('没登记的页面没有 printObject', async () => {
    const { router } = setup()
    await router.push('/basedata/material')
    expect(router.currentRoute.value.meta.printObject).toBeUndefined()
  })

  it('深链接：先加载菜单再装配，直接落到菜单页面而不是 404', async () => {
    const { router } = setup()
    await router.push('/basedata/material')
    expect(router.currentRoute.value.name).toBe('basedata.material.list')
    expect(router.currentRoute.value.meta.menuCode).toBe('basedata.material')
  })

  it('菜单没有的页面、页面未登记的菜单仍是 404', async () => {
    const { router } = setup()
    await router.push('/basedata/not-in-menu')
    expect(router.currentRoute.value.name).toBe('not-found')
    await router.push('/basedata/unknown')
    expect(router.currentRoute.value.name).toBe('not-found')
  })

  it('只加载一次；加载失败时放行且下次导航再尝试', async () => {
    const { router, shell } = setup(() => Promise.resolve(null))
    await router.push('/')
    await router.push('/basedata/material')
    expect(router.currentRoute.value.name).toBe('not-found')
    expect(shell.load).toHaveBeenCalledTimes(2)

    shell.load.mockResolvedValue(menus)
    // 与当前地址相同的导航默认被忽略，重试时需要 force 才会重走守卫
    await router.push({ path: '/basedata/material', force: true })
    expect(router.currentRoute.value.name).toBe('basedata.material.list')
    await router.push('/')
    expect(shell.load).toHaveBeenCalledTimes(3)
  })

  it('回到登录页时移除动态路由并清空外壳数据', async () => {
    const { router, shell } = setup()
    await router.push('/basedata/material')
    expect(router.hasRoute('basedata.material.list')).toBe(true)

    state.authenticated = false
    await router.push({ name: 'login' })
    expect(shell.reset).toHaveBeenCalled()
    expect(router.hasRoute('basedata.material.list')).toBe(false)
  })
})
