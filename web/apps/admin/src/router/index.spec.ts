import { describe, expect, it } from 'vitest'
import { createMemoryHistory } from 'vue-router'

import { createAppRouter, HOME_PAGE_KEY, resolvePage } from './index'

const loader = () => Promise.resolve({ default: {} })

describe('router', () => {
  it('首页取自模块登记的页面', async () => {
    const router = createAppRouter(new Map([[HOME_PAGE_KEY, loader]]), createMemoryHistory())
    await router.push('/')
    expect(router.currentRoute.value.name).toBe('home')
  })

  it('未知路径进入 404', async () => {
    const router = createAppRouter(new Map([[HOME_PAGE_KEY, loader]]), createMemoryHistory())
    await router.push('/no/such/page')
    expect(router.currentRoute.value.name).toBe('not-found')
  })

  it('开发页按 <模块>.dev.<页面> 装配到 /dev/<模块>/<页面>', async () => {
    const registry = new Map([
      [HOME_PAGE_KEY, loader],
      ['kernel.dev.schema_form', loader],
    ])
    const router = createAppRouter(registry, createMemoryHistory())
    await router.push('/dev/kernel/schema_form')
    expect(router.currentRoute.value.name).toBe('kernel.dev.schema_form')
  })

  it('页面 key 未登记时报错', () => {
    expect(() => resolvePage(new Map(), 'basedata.material.list')).toThrow(/not registered/)
  })
})
