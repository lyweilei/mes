import { AuthClient, type IAuthClient } from '@mes/api-client'
import type { AuthSession } from '@mes/shared'
import { inject, type InjectionKey, type Plugin } from 'vue'

/** 登录相关的依赖：会话（令牌、续期）与获取验证码的客户端 */
export interface AuthContext {
  session: Pick<AuthSession, 'isAuthenticated' | 'signIn' | 'signOut' | 'onExpired'>
  authClient: Pick<IAuthClient, 'sendSmsCode'>
}

export const AUTH_CONTEXT: InjectionKey<AuthContext> = Symbol('auth-context')

export function createAuthContext(session: AuthSession): AuthContext {
  return { session, authClient: new AuthClient('', session.http) }
}

/** 以插件形式提供给组件（`useAuth`） */
export function authPlugin(context: AuthContext): Plugin {
  return {
    install(app) {
      app.provide(AUTH_CONTEXT, context)
    },
  }
}

export function useAuth(): AuthContext {
  const context = inject(AUTH_CONTEXT)
  if (!context) {
    throw new Error('Auth context is not provided, install authPlugin first')
  }
  return context
}
