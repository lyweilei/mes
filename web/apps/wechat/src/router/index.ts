import {
  createRouter,
  createWebHistory,
  type RouteLocationRaw,
  type Router,
  type RouterHistory,
} from 'vue-router'

export const LOGIN_ROUTE_NAME = 'login'

/** 路由守卫需要的会话能力 */
export interface AuthState {
  isAuthenticated(): boolean
  onExpired(listener: () => void): () => void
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
  history: RouterHistory = createWebHistory(import.meta.env.BASE_URL),
): Router {
  const router = createRouter({
    history,
    routes: [
      {
        path: '/login',
        name: LOGIN_ROUTE_NAME,
        component: () => import('@/pages/LoginPage.vue'),
        meta: { public: true },
      },
      {
        path: '/',
        component: () => import('@/pages/TabLayout.vue'),
        children: [
          { path: '', name: 'home', component: () => import('@/pages/HomePage.vue') },
          { path: 'mine', name: 'mine', component: () => import('@/pages/MinePage.vue') },
        ],
      },
      { path: '/:pathMatch(.*)*', redirect: '/' },
    ],
  })
  // 未登录 → 登录页（带回跳）；已登录访问登录页 → 回跳地址；会话在使用中失效 → 登录页
  router.beforeEach((to) => {
    if (to.name === LOGIN_ROUTE_NAME) {
      return auth.isAuthenticated() ? safeRedirect(to.query.redirect) : true
    }
    return to.meta.public || auth.isAuthenticated() ? true : loginLocation(to.fullPath)
  })
  auth.onExpired(() => {
    const current = router.currentRoute.value
    if (current.name !== LOGIN_ROUTE_NAME && !current.meta.public) {
      void router.replace(loginLocation(current.fullPath))
    }
  })
  return router
}
