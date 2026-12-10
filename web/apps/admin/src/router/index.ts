import {
  createRouter,
  createWebHistory,
  type RouteRecordRaw,
  type Router,
  type RouterHistory,
} from 'vue-router'

import type { PageLoader } from '@/platform/module/define-module'

/** 首页对应的页面 key */
export const HOME_PAGE_KEY = 'kernel.workbench.home'

/**
 * 按页面 key 取页面组件。
 * 业务路由不在此硬编码：菜单与路由由后端元数据下发后，按页面 key 动态装配（FE-101）。
 */
export function resolvePage(
  registry: ReadonlyMap<string, PageLoader>,
  pageKey: string,
): PageLoader {
  const loader = registry.get(pageKey)
  if (!loader) {
    throw new Error(`Page "${pageKey}" is not registered by any module`)
  }
  return loader
}

export function createAppRouter(
  registry: ReadonlyMap<string, PageLoader>,
  history: RouterHistory = createWebHistory(import.meta.env.BASE_URL),
): Router {
  const routes: RouteRecordRaw[] = [
    {
      path: '/',
      component: () => import('@/platform/layout/AdminLayout.vue'),
      children: [
        { path: '', name: 'home', component: resolvePage(registry, HOME_PAGE_KEY) },
        {
          path: ':pathMatch(.*)*',
          name: 'not-found',
          component: () => import('@/platform/layout/NotFoundPage.vue'),
        },
      ],
    },
  ]
  return createRouter({ history, routes })
}
