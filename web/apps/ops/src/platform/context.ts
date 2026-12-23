import type { AuthSession, OpsApiClients } from '@mes/shared'
import { inject, type InjectionKey } from 'vue'

/** 页面用到的会话能力（登录、退出） */
export type AuthSessionApi = Pick<
  AuthSession,
  | 'isAuthenticated'
  | 'signIn'
  | 'signInWithPassword'
  | 'signInWithWechat'
  | 'bindWechat'
  | 'signOut'
>

export const API_CLIENTS: InjectionKey<OpsApiClients> = Symbol('ops-api-clients')
export const AUTH_SESSION: InjectionKey<AuthSessionApi> = Symbol('ops-auth-session')

function required<T>(key: InjectionKey<T>, name: string): T {
  const value = inject(key)
  if (!value) {
    throw new Error(`${name} is not provided, provide it in the app entry`)
  }
  return value
}

/** 运营后台的 API 客户端（`/ops-api`），由应用入口 `provide` */
export const useApi = (): OpsApiClients => required(API_CLIENTS, 'API clients')
export const useAuthSession = (): AuthSessionApi => required(AUTH_SESSION, 'Auth session')
