import {
  createRouter,
  createWebHistory,
  type RouteRecordRaw,
  type Router,
  type RouterHistory,
} from 'vue-router'

import type { PageLoader } from '@/platform/module/define-module'

import { installAuthGuard, LOGIN_ROUTE_NAME, type AuthState } from './auth-guard'
import {
  installDynamicRoutes,
  LAYOUT_ROUTE_NAME,
  NOT_FOUND_ROUTE_NAME,
  type ShellBridge,
} from './dynamic-routes'

/** 首页对应的页面 key */
export const HOME_PAGE_KEY = 'kernel.workbench.home'

/** 开发页的页面 key：`<模块>.dev.<页面>`，路由为 `/dev/<模块>/<页面>`；模块只在开发环境登记这类页面 */
const DEV_PAGE_KEY = /^([a-z][a-z0-9_]*)\.dev\.([a-z][a-z0-9_]*)$/

function devRoutes(registry: ReadonlyMap<string, PageLoader>): RouteRecordRaw[] {
  return [...registry.entries()].flatMap(([key, loader]) => {
    const match = DEV_PAGE_KEY.exec(key)
    return match ? [{ path: `dev/${match[1]}/${match[2]}`, name: key, component: loader }] : []
  })
}

/**
 * 按页面 key 取页面组件。
 * 业务路由不在此硬编码：菜单由后端元数据下发后，按页面 key 动态装配（`dynamic-routes.ts`，FE-101）。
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
  auth: AuthState,
  history: RouterHistory = createWebHistory(import.meta.env.BASE_URL),
  shell?: ShellBridge,
  printObjects: ReadonlyMap<string, string> = new Map(),
): Router {
  const routes: RouteRecordRaw[] = [
    {
      path: '/privacy/:document(service|personal)',
      component: () => import('@mes/shared/login/LegalPage.vue'),
      meta: { public: true },
    },
    {
      path: '/login',
      name: LOGIN_ROUTE_NAME,
      component: () => import('@/platform/auth/LoginPage.vue'),
      meta: { public: true },
    },
    {
      path: '/login/wechat',
      name: 'login-wechat',
      component: () => import('@/platform/auth/WechatCallbackPage.vue'),
      meta: { public: true },
    },
    {
      path: '/',
      name: LAYOUT_ROUTE_NAME,
      component: () => import('@/platform/layout/AdminLayout.vue'),
      children: [
        { path: '', name: 'home', component: resolvePage(registry, HOME_PAGE_KEY) },
        // 个人中心：不属于业务菜单，所有登录用户可进（FE-111）
        {
          path: 'profile',
          name: 'profile',
          component: () => import('@/platform/profile/ProfilePage.vue'),
        },
        ...devRoutes(registry),
        {
          path: ':pathMatch(.*)*',
          name: NOT_FOUND_ROUTE_NAME,
          component: () => import('@/platform/layout/NotFoundPage.vue'),
        },
      ],
    },
  ]
  const router = createRouter({ history, routes })
  installAuthGuard(router, auth)
  if (shell) {
    installDynamicRoutes(router, registry, shell, printObjects)
  }
  return router
}
