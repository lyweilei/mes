import type { AuthSession } from '@mes/shared'
import { inject, type InjectionKey } from 'vue'

/** 组件用到的会话能力（登录、退出） */
export type AuthSessionApi = Pick<
  AuthSession,
  | 'isAuthenticated'
  | 'signIn'
  | 'signInWithPassword'
  | 'signInWithWechat'
  | 'bindWechat'
  | 'continueWechat'
  | 'signOut'
> &
  Partial<Pick<AuthSession, 'getAccessToken'>>

export const AUTH_SESSION: InjectionKey<AuthSessionApi> = Symbol('auth-session')

export function useAuthSession(): AuthSessionApi {
  const session = inject(AUTH_SESSION)
  if (!session) {
    throw new Error('Auth session is not provided, provide AUTH_SESSION in the app entry')
  }
  return session
}
