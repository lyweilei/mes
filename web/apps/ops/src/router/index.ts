import {
  createRouter,
  createWebHistory,
  type RouteLocationRaw,
  type Router,
  type RouterHistory,
} from 'vue-router'

export const LOGIN_ROUTE_NAME = 'login'
export const HOME_ROUTE_NAME = 'home'
export const ACCOUNTS_ROUTE_NAME = 'accounts'
export const TENANTS_ROUTE_NAME = 'tenants'
export const CONFIG_PACKAGES_ROUTE_NAME = 'config-packages'
export const USAGE_ROUTE_NAME = 'usage'
export const PASSWORD_ROUTE_NAME = 'password'

/** 路由守卫需要的会话能力 */
export interface AuthState {
  isAuthenticated(): boolean
  onExpired(listener: () => void): () => void
}

/** 外壳数据（当前运营账号）的加载与重置，由应用入口接入 */
export interface ShellHooks {
  /** 返回当前账号是否为超级管理员；加载失败返回 null（放行，由页面提示重试） */
  load(): Promise<boolean | null>
  reset(): void
}

/** 登录后回跳地址：只接受站内路径，防止开放重定向 */
export function safeRedirect(value: unknown): string {
  const target = Array.isArray(value) ? value[0] : value
  if (typeof target !== 'string' || !target.startsWith('/') || /^\/[/\\]/.test(target)) {
    return '/'
  }
  return target
}

const loginLocation = (fullPath: string): RouteLocationRaw =>
  fullPath === '/'
    ? { name: LOGIN_ROUTE_NAME }
    : { name: LOGIN_ROUTE_NAME, query: { redirect: fullPath } }

export function createAppRouter(
  auth: AuthState,
  shell: ShellHooks,
  history: RouterHistory = createWebHistory(import.meta.env.BASE_URL),
): Router {
  const router = createRouter({
    history,
    routes: [
      {
        path: '/privacy/:document(service|personal)',
        component: () => import('@mes/shared/login/LegalPage.vue'),
        meta: { public: true },
      },
      {
        path: '/login',
        name: LOGIN_ROUTE_NAME,
        component: () => import('@/pages/LoginPage.vue'),
        meta: { public: true },
      },
      {
        path: '/login/wechat',
        name: 'login-wechat',
        component: () => import('@/pages/OpsWechatCallbackPage.vue'),
        meta: { public: true },
      },
      {
        path: '/',
        component: () => import('@/pages/OpsLayout.vue'),
        children: [
          { path: '', name: HOME_ROUTE_NAME, component: () => import('@/pages/HomePage.vue') },
          {
            path: 'tenants',
            name: TENANTS_ROUTE_NAME,
            component: () => import('@/pages/tenants/TenantsPage.vue'),
          },
          {
            path: 'config-packages',
            name: CONFIG_PACKAGES_ROUTE_NAME,
            component: () => import('@/pages/config-packages/ConfigPackagesPage.vue'),
          },
          {
            path: 'usage',
            name: USAGE_ROUTE_NAME,
            component: () => import('@/pages/usage/UsagePage.vue'),
          },
          {
            path: 'password',
            name: PASSWORD_ROUTE_NAME,
            component: () => import('@/pages/PasswordPage.vue'),
          },
          {
            path: 'accounts',
            name: ACCOUNTS_ROUTE_NAME,
            component: () => import('@/pages/accounts/AccountsPage.vue'),
            meta: { superAdminOnly: true },
          },
        ],
      },
      { path: '/:pathMatch(.*)*', redirect: '/' },
    ],
  })

  // 未登录 → 登录页（带回跳）；已登录访问登录页 → 回跳地址；会话在使用中失效 → 登录页；
  // 只有超级管理员能进账号管理（接口同样拦截，这里只是不让其他人看到一个必然 403 的页面）
  router.beforeEach(async (to) => {
    if (to.name === LOGIN_ROUTE_NAME) {
      return auth.isAuthenticated() ? safeRedirect(to.query.redirect) : true
    }
    if (to.meta.public) {
      return true
    }
    if (!auth.isAuthenticated()) {
      return loginLocation(to.fullPath)
    }
    if (to.meta.superAdminOnly && (await shell.load()) === false) {
      return { name: HOME_ROUTE_NAME }
    }
    return true
  })
  auth.onExpired(() => {
    shell.reset()
    const current = router.currentRoute.value
    if (current.name !== LOGIN_ROUTE_NAME && !current.meta.public) {
      void router.replace(loginLocation(current.fullPath))
    }
  })
  return router
}
