import type { ApiClients, AuthSession } from '@mes/shared'
import { inject, type InjectionKey } from 'vue'

/** 微信端用到的会话能力 */
export type AuthSessionApi = Pick<AuthSession, 'isAuthenticated' | 'signIn' | 'signOut'>

export const API_CLIENTS: InjectionKey<ApiClients> = Symbol('api-clients')
export const AUTH_SESSION: InjectionKey<AuthSessionApi> = Symbol('auth-session')

function required<T>(key: InjectionKey<T>, name: string): T {
  const value = inject(key)
  if (!value) {
    throw new Error(`${name} is not provided, provide it in the app entry`)
  }
  return value
}

/** 生成的 API 客户端（与后台端共用 `@mes/shared`），由应用入口 `provide` */
export const useApi = (): ApiClients => required(API_CLIENTS, 'API clients')
export const useAuthSession = (): AuthSessionApi => required(AUTH_SESSION, 'Auth session')
