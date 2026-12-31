import type { MenuNode } from '@mes/api-client'
import type { RouteRecordRaw, Router } from 'vue-router'

import type { PageLoader } from '@/platform/module/define-module'

import { LOGIN_ROUTE_NAME } from './auth-guard'

/** 外壳布局路由名，后端菜单对应的页面作为它的子路由装配 */
export const LAYOUT_ROUTE_NAME = 'layout'
export const NOT_FOUND_ROUTE_NAME = 'not-found'

/** 外壳数据的加载与清空，由应用入口接入（router 不依赖 Pinia 与 API 客户端） */
export interface ShellBridge {
  /** 确保外壳数据已加载；返回菜单树，加载失败返回 `null`（菜单区会提示重试） */
  load(): Promise<MenuNode[] | null>
  /** 回到登录页时清空，换账号登录看不到上一个账号的数据与路由 */
  reset(): void
}

const SEGMENT = /^[a-z][a-z0-9-]*$/

/**
 * 菜单路由 → 页面 key 的约定：`/<模块>/<对象>[/<页面>]` ↔ `<模块>.<对象>.<页面>`，
 * 页面缺省为 `list`；路由里的连字符对应页面 key 的下划线（`/basedata/defect-item` →
 * `basedata.defect_item.list`）。不符合约定返回 `null`。
 */
export function pageKeyForRoute(route: string): string | null {
  const segments = route.replace(/^\//, '').split('/')
  if (segments.length < 2 || segments.length > 3 || !segments.every((s) => SEGMENT.test(s))) {
    return null
  }
  const [module, object, page = 'list'] = segments.map((s) => s.replaceAll('-', '_'))
  return `${module}.${object}.${page}`
}

function collectRoutes(menus: readonly MenuNode[]): { code: string; route: string }[] {
  return menus.flatMap((node) => [
    ...(node.route ? [{ code: node.code, route: node.route }] : []),
    ...collectRoutes(node.children),
  ])
}

/**
 * 按后端菜单装配路由：菜单里有路由、且前端模块登记了对应页面 key 才生效；
 * 其余（后端没给的菜单、没登记的页面）保持 404，所以没有权限的页面根本没有路由。
 * 返回移除这些路由的函数。
 */
export function addMenuRoutes(
  router: Router,
  menus: readonly MenuNode[],
  registry: ReadonlyMap<string, PageLoader>,
  printObjects: ReadonlyMap<string, string> = new Map(),
): () => void {
  const removers: (() => void)[] = []
  const added = new Set<string>()
  for (const { code, route } of collectRoutes(menus)) {
    const key = pageKeyForRoute(route)
    const loader = key ? registry.get(key) : undefined
    if (!key || !loader || added.has(route) || router.hasRoute(key)) {
      continue
    }
    added.add(route)
    const record: RouteRecordRaw = {
      path: route,
      name: key,
      component: loader,
      meta: { menuCode: code, printObject: printObjects.get(key) },
    }
    removers.push(router.addRoute(LAYOUT_ROUTE_NAME, record))
  }
  return () => removers.forEach((remove) => remove())
}

/**
 * 动态路由（FE-101）：进入需要登录的页面前先加载外壳数据并按菜单装配路由，
 * 因此直接打开或刷新 `/basedata/material` 这类深链接也能落到正确页面；
 * 回到登录页时移除这些路由并清空外壳数据。
 */
export function installDynamicRoutes(
  router: Router,
  registry: ReadonlyMap<string, PageLoader>,
  shell: ShellBridge,
  printObjects: ReadonlyMap<string, string> = new Map(),
): void {
  let removeRoutes: (() => void) | null = null

  router.beforeEach(async (to) => {
    if (to.name === LOGIN_ROUTE_NAME) {
      removeRoutes?.()
      removeRoutes = null
      shell.reset()
      return true
    }
    if (to.meta.public || removeRoutes) {
      return true
    }
    const menus = await shell.load()
    if (!menus) {
      return true
    }
    removeRoutes = addMenuRoutes(router, menus, registry, printObjects)
    // 刚装配的路由可能就是这次要去的地方：重新解析一次
    return to.name === NOT_FOUND_ROUTE_NAME &&
      router.resolve(to.fullPath).name !== NOT_FOUND_ROUTE_NAME
      ? { path: to.path, query: to.query, hash: to.hash, replace: true }
      : true
  })
}
