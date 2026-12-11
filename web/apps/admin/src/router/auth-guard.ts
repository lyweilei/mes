import type { RouteLocationRaw, Router } from 'vue-router'

/** 登录页的路由名 */
export const LOGIN_ROUTE_NAME = 'login'

/** 路由守卫需要的会话能力 */
export interface AuthState {
  isAuthenticated(): boolean
  onExpired(listener: () => void): () => void
}

/**
 * 登录后回跳地址：只接受站内路径，防止 `?redirect=//evil.example` 这类开放重定向。
 */
export function safeRedirect(value: unknown): string {
  const target = Array.isArray(value) ? value[0] : value
  if (typeof target !== 'string' || !target.startsWith('/') || /^\/[/\\]/.test(target)) {
    return '/'
  }
  return target
}

function loginLocation(fullPath: string): RouteLocationRaw {
  return fullPath === '/'
    ? { name: LOGIN_ROUTE_NAME }
    : { name: LOGIN_ROUTE_NAME, query: { redirect: fullPath } }
}

/**
 * 路由守卫（FE-004）：
 * - 未登录访问需要登录的页面 → 登录页，登录后回到原页面
 * - 已登录访问登录页 → 回跳地址或首页
 * - 会话在使用中失效（续期被拒）→ 登录页
 */
export function installAuthGuard(router: Router, auth: AuthState): void {
  router.beforeEach((to) => {
    if (to.name === LOGIN_ROUTE_NAME) {
      return auth.isAuthenticated() ? safeRedirect(to.query.redirect) : true
    }
    if (to.meta.public || auth.isAuthenticated()) {
      return true
    }
    return loginLocation(to.fullPath)
  })

  auth.onExpired(() => {
    const current = router.currentRoute.value
    if (current.name !== LOGIN_ROUTE_NAME && !current.meta.public) {
      void router.replace(loginLocation(current.fullPath))
    }
  })
}
