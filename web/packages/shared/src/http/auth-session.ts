import { isProblemDetails } from '@mes/api-client'

import { getOrCreateDeviceId } from './device-id'
import { createStorageTokenStore, type SessionTokens, type TokenStore } from './token-store'

/** 生成的 API 客户端接受的 fetch 形状（构造参数 `http`，ADR 0010 #8） */
export interface HttpFetch {
  fetch(url: RequestInfo, init?: RequestInit): Promise<Response>
}

type FetchFn = (input: RequestInfo, init?: RequestInit) => Promise<Response>

/** 令牌端点（OAuth 2.0，表单）与吊销端点，不在生成的客户端里（ADR 0008 #5） */
export const TOKEN_ROUTE = '/api/auth/token'
export const REVOCATION_ROUTE = '/api/auth/revoke'
export const SMS_CODE_GRANT_TYPE = 'sms_code'
export const DEVICE_ID_HEADER = 'X-Device-Id'
export const REQUEST_ID_HEADER = 'X-Request-Id'

/** 访问令牌剩余不足此时长即提前续期，避免请求在路上过期 */
export const REFRESH_SKEW_MS = 60_000
const REFRESH_LOCK_NAME = 'mes.auth.refresh'
const WRITE_METHODS = new Set(['POST', 'PUT', 'PATCH', 'DELETE'])

/** 令牌端点返回了非 ProblemDetails 的失败（协议层错误或网关错误） */
export class TokenRequestError extends Error {
  constructor(
    readonly status: number,
    readonly error: string | undefined,
  ) {
    super(`Token request failed with status ${status}${error ? ` (${error})` : ''}`)
    this.name = 'TokenRequestError'
  }
}

/** 一个登录入口的端点与授权类型；默认是租户入口，运营后台用 `OPS_AUTH_ENDPOINTS`（ADR 0073 #2） */
export interface AuthEndpoints {
  tokenRoute: string
  revocationRoute: string
  /** 验证码登录的授权类型 */
  smsCodeGrantType: string
  /** 手机号 + 密码登录的授权类型 */
  passwordGrantType: string
  /** 微信扫码回调登录、扫码后绑定账号的授权类型 */
  wechatCodeGrantType: string
  wechatBindGrantType: string
}

/** 微信扫码相关的授权类型（只有租户入口支持） */
export const WECHAT_CODE_GRANT_TYPE = 'wechat_code'
export const WECHAT_BIND_GRANT_TYPE = 'wechat_bind'

export const TENANT_AUTH_ENDPOINTS: AuthEndpoints = {
  tokenRoute: TOKEN_ROUTE,
  revocationRoute: REVOCATION_ROUTE,
  smsCodeGrantType: SMS_CODE_GRANT_TYPE,
  passwordGrantType: 'phone_password',
  wechatCodeGrantType: WECHAT_CODE_GRANT_TYPE,
  wechatBindGrantType: WECHAT_BIND_GRANT_TYPE,
}

/** 运营后台入口：与租户入口各自只处理自己的授权类型，串用返回 400 */
export const OPS_AUTH_ENDPOINTS: AuthEndpoints = {
  tokenRoute: '/ops-api/auth/token',
  revocationRoute: '/ops-api/auth/revoke',
  smsCodeGrantType: 'ops_sms_code',
  passwordGrantType: 'ops_phone_password',
  wechatCodeGrantType: 'ops_wechat_code',
  wechatBindGrantType: 'ops_wechat_bind',
}

export interface AuthSessionOptions {
  /** 登录入口，默认租户入口 */
  endpoints?: AuthEndpoints
  /** 接口根地址，默认同源 */
  baseUrl?: string
  /** 默认 `globalThis.fetch` */
  fetch?: FetchFn
  /** 令牌与设备标识的存储，默认 localStorage */
  storage?: Storage
  tokenStore?: TokenStore
  /** 跨标签页互斥续期，默认 `navigator.locks`；不支持时只在本页内合并 */
  locks?: Pick<LockManager, 'request'> | null
  now?: () => number
}

export interface AuthSession {
  /** 传给生成的客户端：自动带令牌、设备标识、写操作的 `X-Request-Id`，并自动续期 */
  readonly http: HttpFetch
  readonly deviceId: string
  /** 本地有会话（刷新令牌）；会话是否仍有效以服务端为准，失效时触发 `onExpired` */
  isAuthenticated(): boolean
  /** 手机号 + 验证码登录；失败时抛出 ProblemDetails 或 `TokenRequestError` */
  /** `factoryCode` 仅在手机号属于多个工厂时需要（服务端返回 `auth.login.factory_required`）。 */
  signIn(phone: string, code: string, factoryCode?: string): Promise<void>
  /** 手机号 + 密码登录；`factoryCode` 同上。 */
  signInWithPassword(phone: string, password: string, factoryCode?: string): Promise<void>
  /** 微信扫码回调（code + state）登录；未绑定账号时抛 `auth.wechat.not_bound`，其 `args.bindTicket` 用于 `bindWechat`。 */
  signInWithWechat(code: string, state: string, factoryCode?: string): Promise<void>
  /** 微信扫码后未绑定：用绑定凭据 + 手机号 + 验证码绑定并登录。 */
  bindWechat(bindTicket: string, phone: string, code: string, factoryCode?: string): Promise<void>
  /** 扫码命中多个工厂（`auth.login.factory_required` 带 `args.bindTicket`）：补上工厂代码继续登录，不必重新扫码。 */
  continueWechat(bindTicket: string, factoryCode: string): Promise<void>
  /** 退出登录：先清本地，再尽力吊销刷新令牌 */
  signOut(): Promise<void>
  /** 当前可用的访问令牌（必要时先续期）；没有会话时为 null。给无法走 `http` 的长连接（SignalR）取令牌用 */
  getAccessToken(): Promise<string | null>
  /** 请求因未登录被拒且无法续期（会话过期、已吊销、在其他标签页退出）时通知；返回取消订阅函数 */
  onExpired(listener: () => void): () => void
}

interface TokenResponse {
  access_token?: unknown
  refresh_token?: unknown
  expires_in?: unknown
  error?: unknown
}

function newRequestId(): string {
  return crypto.randomUUID()
}

export function createAuthSession(options: AuthSessionOptions = {}): AuthSession {
  const baseUrl = options.baseUrl ?? ''
  const endpoints = options.endpoints ?? TENANT_AUTH_ENDPOINTS
  const baseFetch: FetchFn = options.fetch ?? ((input, init) => globalThis.fetch(input, init))
  const storage = options.storage ?? globalThis.localStorage
  const store = options.tokenStore ?? createStorageTokenStore(storage)
  const locks = options.locks === undefined ? (globalThis.navigator?.locks ?? null) : options.locks
  const now = options.now ?? Date.now
  const deviceId = getOrCreateDeviceId(storage)
  const expiredListeners = new Set<() => void>()
  let refreshing: Promise<string | null> | null = null

  function postForm(route: string, form: Record<string, string>): Promise<Response> {
    return baseFetch(baseUrl + route, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/x-www-form-urlencoded',
        Accept: 'application/json',
        [DEVICE_ID_HEADER]: deviceId,
      },
      body: new URLSearchParams(form).toString(),
    })
  }

  async function readJson(response: Response): Promise<unknown> {
    const text = await response.text()
    try {
      return text === '' ? null : (JSON.parse(text) as unknown)
    } catch {
      return null
    }
  }

  /** 请求令牌端点；成功返回新令牌，失败抛 ProblemDetails / TokenRequestError */
  async function requestToken(
    form: Record<string, string>,
    previous?: SessionTokens,
  ): Promise<SessionTokens> {
    const response = await postForm(endpoints.tokenRoute, form)
    const body = await readJson(response)
    if (!response.ok) {
      if (isProblemDetails(body)) {
        throw body
      }
      const error = (body as TokenResponse | null)?.error
      throw new TokenRequestError(response.status, typeof error === 'string' ? error : undefined)
    }
    const token = (body ?? {}) as TokenResponse
    const refreshToken =
      typeof token.refresh_token === 'string' ? token.refresh_token : previous?.refreshToken
    if (
      typeof token.access_token !== 'string' ||
      typeof token.expires_in !== 'number' ||
      !refreshToken
    ) {
      throw new TokenRequestError(response.status, 'invalid_token_response')
    }
    return {
      accessToken: token.access_token,
      refreshToken,
      accessTokenExpiresAt: now() + token.expires_in * 1000,
    }
  }

  function expire(): void {
    store.clear()
    for (const listener of [...expiredListeners]) {
      listener()
    }
  }

  function isFresh(tokens: SessionTokens): boolean {
    return tokens.accessTokenExpiresAt - now() > REFRESH_SKEW_MS
  }

  /**
   * 续期并返回新的访问令牌；会话已失效返回 null（并清掉本地令牌）。
   * `stale` 是调用方手里已不可用的访问令牌：若存储里已换成别的有效令牌（其他请求或标签页刚续过），直接用它，
   * 避免同一个刷新令牌被并发使用。网络故障时抛出，不清会话。
   */
  async function renew(stale: string): Promise<string | null> {
    const current = store.read()
    if (current === null) {
      return null
    }
    if (current.accessToken !== stale && isFresh(current)) {
      return current.accessToken
    }
    try {
      const renewed = await requestToken(
        { grant_type: 'refresh_token', refresh_token: current.refreshToken },
        current,
      )
      store.write(renewed)
      return renewed.accessToken
    } catch (error) {
      // 服务端拒绝续期（会话过期、已吊销、账号停用）即会话失效；其余错误（网络、5xx）原样抛出
      if (isProblemDetails(error) || (error instanceof TokenRequestError && error.status < 500)) {
        store.clear()
        return null
      }
      throw error
    }
  }

  function refresh(stale: string): Promise<string | null> {
    if (refreshing === null) {
      // lib.dom 把 request 的返回类型写成 Promise<回调返回值>，实际会展开回调返回的 Promise
      const pending = locks
        ? (locks.request(REFRESH_LOCK_NAME, () => renew(stale)) as unknown as Promise<
            string | null
          >)
        : renew(stale)
      refreshing = pending.finally(() => {
        refreshing = null
      })
    }
    return refreshing
  }

  async function currentAccessToken(): Promise<string | null> {
    const tokens = store.read()
    if (tokens === null) {
      return null
    }
    return isFresh(tokens) ? tokens.accessToken : refresh(tokens.accessToken)
  }

  async function authorizedFetch(input: RequestInfo, init?: RequestInit): Promise<Response> {
    const headers = new Headers(init?.headers)
    headers.set(DEVICE_ID_HEADER, deviceId)
    const method = (init?.method ?? 'GET').toUpperCase()
    // 写操作按请求幂等（ADR 0018）：401 续期后重发沿用同一个 ID
    if (WRITE_METHODS.has(method) && !headers.has(REQUEST_ID_HEADER)) {
      headers.set(REQUEST_ID_HEADER, newRequestId())
    }

    const token = await currentAccessToken()
    if (token !== null) {
      headers.set('Authorization', `Bearer ${token}`)
    }
    const response = await baseFetch(input, { ...init, headers })
    if (response.status !== 401) {
      return response
    }

    // 访问令牌被拒（如本机时钟偏差、服务端提前失效）：续期一次后重发；无法恢复即会话失效
    const renewed = token === null ? null : await refresh(token)
    if (renewed === null) {
      expire()
      return response
    }
    headers.set('Authorization', `Bearer ${renewed}`)
    const retried = await baseFetch(input, { ...init, headers })
    if (retried.status === 401) {
      expire()
    }
    return retried
  }

  return {
    http: { fetch: authorizedFetch },
    deviceId,
    isAuthenticated: () => store.read() !== null,
    async getAccessToken() {
      const hadSession = store.read() !== null
      const token = await currentAccessToken()
      // 续期被拒（刷新令牌过期或已吊销）与 http.fetch 同样视为会话失效，让登录守卫带回登录页
      if (token === null && hadSession) {
        expire()
      }
      return token
    },
    async signIn(phone, code, factoryCode) {
      const params: Record<string, string> = { grant_type: endpoints.smsCodeGrantType, phone, code }
      if (factoryCode) {
        params.factory_code = factoryCode
      }
      const tokens = await requestToken(params)
      store.write(tokens)
    },
    async signInWithPassword(phone, password, factoryCode) {
      const params: Record<string, string> = {
        grant_type: endpoints.passwordGrantType,
        phone,
        password,
      }
      if (factoryCode) {
        params.factory_code = factoryCode
      }
      store.write(await requestToken(params))
    },
    async signInWithWechat(code, state, factoryCode) {
      const params: Record<string, string> = {
        grant_type: endpoints.wechatCodeGrantType,
        code,
        state,
      }
      if (factoryCode) {
        params.factory_code = factoryCode
      }
      store.write(await requestToken(params))
    },
    async continueWechat(bindTicket, factoryCode) {
      store.write(
        await requestToken({
          grant_type: endpoints.wechatCodeGrantType,
          bind_ticket: bindTicket,
          factory_code: factoryCode,
        }),
      )
    },
    async bindWechat(bindTicket, phone, code, factoryCode) {
      const params: Record<string, string> = {
        grant_type: endpoints.wechatBindGrantType,
        bind_ticket: bindTicket,
        phone,
        code,
      }
      if (factoryCode) {
        params.factory_code = factoryCode
      }
      store.write(await requestToken(params))
    },
    async signOut() {
      const tokens = store.read()
      store.clear()
      if (tokens === null) {
        return
      }
      try {
        await postForm(endpoints.revocationRoute, {
          token: tokens.refreshToken,
          token_type_hint: 'refresh_token',
        })
      } catch {
        // 吊销失败不影响本地退出；刷新令牌最长 7 天后自然过期
      }
    },
    onExpired(listener) {
      expiredListeners.add(listener)
      return () => expiredListeners.delete(listener)
    },
  }
}
