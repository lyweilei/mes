import type { ProblemDetails } from '@mes/api-client'
import { describe, expect, it, vi } from 'vitest'

import {
  createAuthSession,
  DEVICE_ID_HEADER,
  OPS_AUTH_ENDPOINTS,
  REFRESH_SKEW_MS,
  REQUEST_ID_HEADER,
  REVOCATION_ROUTE,
  TOKEN_ROUTE,
  TokenRequestError,
} from './auth-session'
import { MemoryStorage } from './test-memory-storage'
import { createStorageTokenStore, TOKEN_STORAGE_KEY } from './token-store'

interface Call {
  url: string
  method: string
  headers: Headers
  body: string
}

type Responder = (call: Call) => Response | Promise<Response>

const json = (status: number, body: unknown, type = 'application/json') =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': type } })

const tokenBody = (access: string, refresh?: string) => ({
  access_token: access,
  token_type: 'Bearer',
  expires_in: 900,
  ...(refresh ? { refresh_token: refresh } : {}),
})

const problem = (status: number, code: string): ProblemDetails => ({
  status,
  code,
  messageKey: `error.${code}`,
  traceId: 't',
})

function setup(
  initial: Record<string, Responder>,
  start = 1_000_000,
  endpoints?: typeof OPS_AUTH_ENDPOINTS,
) {
  const responders = { ...initial }
  let clock = start
  const calls: Call[] = []
  const storage = new MemoryStorage()
  const fetch = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
    const call: Call = {
      url: String(input),
      method: init?.method ?? 'GET',
      headers: new Headers(init?.headers),
      body: typeof init?.body === 'string' ? init.body : '',
    }
    calls.push(call)
    const responder = responders[call.url]
    if (!responder) {
      throw new Error(`unexpected ${call.url}`)
    }
    return responder(call)
  })
  const session = createAuthSession({ fetch, storage, locks: null, now: () => clock, endpoints })
  const store = createStorageTokenStore(storage)
  return {
    session,
    store,
    calls,
    responders,
    storage,
    advance: (ms: number) => {
      clock += ms
    },
    form: (call: Call | undefined) => Object.fromEntries(new URLSearchParams(call?.body ?? '')),
  }
}

describe('密码与微信登录', () => {
  it('密码登录用 phone_password，带工厂代码时附加 factory_code', async () => {
    const { session, calls, form } = setup({
      [TOKEN_ROUTE]: () => json(200, tokenBody('a1', 'r1')),
    })

    await session.signInWithPassword('13800138000', 'Passw0rd-1', 'F01')

    expect(form(calls[0])).toEqual({
      grant_type: 'phone_password',
      phone: '13800138000',
      password: 'Passw0rd-1',
      factory_code: 'F01',
    })
  })

  it('运营入口密码登录用 ops_phone_password', async () => {
    const { session, calls, form } = setup(
      { [OPS_AUTH_ENDPOINTS.tokenRoute]: () => json(200, tokenBody('a1', 'r1')) },
      1_000_000,
      OPS_AUTH_ENDPOINTS,
    )

    await session.signInWithPassword('13800138000', 'Passw0rd-1')

    expect(form(calls[0])).toMatchObject({ grant_type: 'ops_phone_password' })
  })

  it('运营入口微信扫码使用 ops_wechat_code / ops_wechat_bind', async () => {
    const { session, calls, form } = setup(
      { [OPS_AUTH_ENDPOINTS.tokenRoute]: () => json(200, tokenBody('a1', 'r1')) },
      1_000_000,
      OPS_AUTH_ENDPOINTS,
    )

    await session.signInWithWechat('c', 's')
    await session.bindWechat('ticket', '13800138000', '123456')

    expect(form(calls[0])).toMatchObject({ grant_type: 'ops_wechat_code' })
    expect(form(calls[1])).toMatchObject({ grant_type: 'ops_wechat_bind' })
  })

  it('扫码命中多个工厂时用凭据 + 工厂代码继续，不带 code / state', async () => {
    const { session, calls, form } = setup({
      [TOKEN_ROUTE]: () => json(200, tokenBody('a1', 'r1')),
    })

    await session.continueWechat('ticket', 'F02')

    expect(form(calls[0])).toEqual({
      grant_type: 'wechat_code',
      bind_ticket: 'ticket',
      factory_code: 'F02',
    })
  })

  it('微信扫码与绑定使用 wechat_code / wechat_bind', async () => {
    const { session, calls, form } = setup({
      [TOKEN_ROUTE]: () => json(200, tokenBody('a1', 'r1')),
    })

    await session.signInWithWechat('c', 's')
    await session.bindWechat('ticket', '13800138000', '123456')

    expect(form(calls[0])).toEqual({ grant_type: 'wechat_code', code: 'c', state: 's' })
    expect(form(calls[1])).toEqual({
      grant_type: 'wechat_bind',
      bind_ticket: 'ticket',
      phone: '13800138000',
      code: '123456',
    })
  })
})

describe('signIn', () => {
  it('以 sms_code 授权类型提交表单并保存令牌', async () => {
    const { session, store, calls, form } = setup({
      [TOKEN_ROUTE]: () => json(200, tokenBody('a1', 'r1')),
    })

    expect(session.isAuthenticated()).toBe(false)
    await session.signIn('13800138000', '123456')

    expect(session.isAuthenticated()).toBe(true)
    expect(store.read()).toEqual({
      accessToken: 'a1',
      refreshToken: 'r1',
      accessTokenExpiresAt: 1_000_000 + 900_000,
    })
    expect(calls[0]?.method).toBe('POST')
    expect(calls[0]?.headers.get('Content-Type')).toBe('application/x-www-form-urlencoded')
    expect(calls[0]?.headers.get(DEVICE_ID_HEADER)).toBe(session.deviceId)
    expect(form(calls[0])).toEqual({
      grant_type: 'sms_code',
      phone: '13800138000',
      code: '123456',
    })
  })

  it('业务失败抛出 ProblemDetails', async () => {
    const { session } = setup({
      [TOKEN_ROUTE]: () =>
        json(400, problem(400, 'auth.sms.code_invalid'), 'application/problem+json'),
    })
    await expect(session.signIn('13800138000', '000000')).rejects.toMatchObject({
      code: 'auth.sms.code_invalid',
    })
    expect(session.isAuthenticated()).toBe(false)
  })

  it('协议层失败抛出 TokenRequestError', async () => {
    const { session } = setup({ [TOKEN_ROUTE]: () => json(400, { error: 'invalid_request' }) })
    const error: unknown = await session.signIn('1', '2').catch((e: unknown) => e)
    expect(error).toBeInstanceOf(TokenRequestError)
    expect(error).toMatchObject({ status: 400, error: 'invalid_request' })
  })

  it('响应缺少令牌时视为失败', async () => {
    const { session } = setup({ [TOKEN_ROUTE]: () => new Response('', { status: 200 }) })
    await expect(session.signIn('1', '2')).rejects.toBeInstanceOf(TokenRequestError)
  })
})

describe('http', () => {
  async function signedIn(responders: Record<string, Responder>) {
    const ctx = setup({ [TOKEN_ROUTE]: () => json(200, tokenBody('a1', 'r1')), ...responders })
    await ctx.session.signIn('13800138000', '123456')
    ctx.calls.length = 0
    return ctx
  }

  const urls = (calls: Call[]) => calls.map((c) => c.url)

  it('带访问令牌与设备标识；读操作不带 X-Request-Id', async () => {
    const { session, calls } = await signedIn({ '/api/x': () => json(200, {}) })
    await session.http.fetch('/api/x', { method: 'GET', headers: { Accept: 'application/json' } })

    expect(calls[0]?.headers.get('Authorization')).toBe('Bearer a1')
    expect(calls[0]?.headers.get(DEVICE_ID_HEADER)).toBe(session.deviceId)
    expect(calls[0]?.headers.get('Accept')).toBe('application/json')
    expect(calls[0]?.headers.has(REQUEST_ID_HEADER)).toBe(false)
  })

  it('写操作自动生成 X-Request-Id，调用方已提供时沿用', async () => {
    const { session, calls } = await signedIn({ '/api/x': () => json(200, {}) })
    await session.http.fetch('/api/x', { method: 'post' })
    await session.http.fetch('/api/x', { method: 'PUT', headers: { [REQUEST_ID_HEADER]: 'r-1' } })

    expect(calls[0]?.headers.get(REQUEST_ID_HEADER)).toMatch(/^[0-9a-f-]{36}$/)
    expect(calls[1]?.headers.get(REQUEST_ID_HEADER)).toBe('r-1')
  })

  it('未登录时不带 Authorization', async () => {
    const { session, calls } = setup({ '/api/auth/sms-codes': () => json(200, {}) })
    await session.http.fetch('/api/auth/sms-codes', { method: 'POST' })
    expect(calls[0]?.headers.has('Authorization')).toBe(false)
  })

  it('getAccessToken：未登录为 null；已登录返回当前令牌，临近过期先续期', async () => {
    const anon = setup({})
    expect(await anon.session.getAccessToken()).toBeNull()

    const ctx = await signedIn({})
    expect(await ctx.session.getAccessToken()).toBe('a1')
    ctx.responders[TOKEN_ROUTE] = () => json(200, tokenBody('a2', 'r2'))
    ctx.advance(REFRESH_SKEW_MS + 3_600_000)
    expect(await ctx.session.getAccessToken()).toBe('a2')
  })

  it('getAccessToken：续期被拒时通知会话失效', async () => {
    const ctx = await signedIn({})
    const expired = vi.fn()
    ctx.session.onExpired(expired)
    ctx.responders[TOKEN_ROUTE] = () => json(400, { error: 'invalid_grant' })
    ctx.advance(REFRESH_SKEW_MS + 3_600_000)

    expect(await ctx.session.getAccessToken()).toBeNull()
    expect(expired).toHaveBeenCalledTimes(1)
  })

  it('访问令牌临近过期时先续期，并发请求只续期一次', async () => {
    const ctx = await signedIn({ '/api/x': () => json(200, {}) })
    ctx.responders[TOKEN_ROUTE] = () => json(200, tokenBody('a2', 'r2'))
    ctx.advance(900_000 - 30_000)

    await Promise.all([ctx.session.http.fetch('/api/x'), ctx.session.http.fetch('/api/x')])

    expect(urls(ctx.calls)).toEqual([TOKEN_ROUTE, '/api/x', '/api/x'])
    expect(ctx.form(ctx.calls[0])).toEqual({ grant_type: 'refresh_token', refresh_token: 'r1' })
    expect(ctx.calls[1]?.headers.get('Authorization')).toBe('Bearer a2')
    expect(ctx.calls[2]?.headers.get('Authorization')).toBe('Bearer a2')
    expect(ctx.store.read()?.refreshToken).toBe('r2')
  })

  it('续期响应不含新刷新令牌时沿用原刷新令牌', async () => {
    const ctx = await signedIn({ '/api/x': () => json(200, {}) })
    ctx.responders[TOKEN_ROUTE] = () => json(200, tokenBody('a2'))
    ctx.advance(900_000)

    await ctx.session.http.fetch('/api/x')

    expect(ctx.store.read()).toMatchObject({ accessToken: 'a2', refreshToken: 'r1' })
  })

  it('其他标签页已续期时直接使用存储里的新令牌', async () => {
    const ctx = await signedIn({ '/api/x': () => json(200, {}) })
    ctx.advance(900_000)
    // 模拟另一个标签页在本页读取之后写入了新令牌
    const read = ctx.store.read()!
    const otherTab = { accessToken: 'a9', refreshToken: 'r9', accessTokenExpiresAt: 1e12 }
    let first = true
    ctx.storage.getItem = () => {
      const value = first ? read : otherTab
      first = false
      return JSON.stringify(value)
    }

    await ctx.session.http.fetch('/api/x')

    expect(urls(ctx.calls)).toEqual(['/api/x'])
    expect(ctx.calls[0]?.headers.get('Authorization')).toBe('Bearer a9')
  })

  it('收到 401 时续期一次并用同一个 X-Request-Id 重发', async () => {
    let attempts = 0
    const ctx = await signedIn({
      '/api/x': () => (++attempts === 1 ? json(401, {}) : json(200, { ok: true })),
    })
    ctx.responders[TOKEN_ROUTE] = () => json(200, tokenBody('a2', 'r2'))

    const response = await ctx.session.http.fetch('/api/x', { method: 'POST', body: '{}' })

    expect(response.status).toBe(200)
    expect(urls(ctx.calls)).toEqual(['/api/x', TOKEN_ROUTE, '/api/x'])
    expect(ctx.calls[2]?.headers.get('Authorization')).toBe('Bearer a2')
    expect(ctx.calls[2]?.body).toBe('{}')
    expect(ctx.calls[2]?.headers.get(REQUEST_ID_HEADER)).toBe(
      ctx.calls[0]?.headers.get(REQUEST_ID_HEADER),
    )
  })

  it.each([
    ['ProblemDetails', () => json(401, problem(401, 'auth.session.expired'))],
    ['协议错误', () => json(400, { error: 'invalid_grant' })],
  ])('续期被拒（%s）即会话失效：清令牌并通知', async (_, refused) => {
    const ctx = await signedIn({ '/api/x': () => json(401, {}) })
    ctx.responders[TOKEN_ROUTE] = refused
    const expired = vi.fn()
    ctx.session.onExpired(expired)
    ctx.advance(900_000)

    const response = await ctx.session.http.fetch('/api/x')

    expect(response.status).toBe(401)
    expect(ctx.session.isAuthenticated()).toBe(false)
    expect(expired).toHaveBeenCalledTimes(1)
    // 续期被拒后请求不带令牌发出
    expect(ctx.calls[1]?.headers.has('Authorization')).toBe(false)
  })

  it('续期后仍 401 即会话失效', async () => {
    const ctx = await signedIn({ '/api/x': () => json(401, {}) })
    ctx.responders[TOKEN_ROUTE] = () => json(200, tokenBody('a2', 'r2'))
    const expired = vi.fn()
    ctx.session.onExpired(expired)

    await ctx.session.http.fetch('/api/x')

    expect(expired).toHaveBeenCalledTimes(1)
    expect(ctx.session.isAuthenticated()).toBe(false)
  })

  it('续期遇到网络或服务端故障时抛出且保留会话', async () => {
    const ctx = await signedIn({ '/api/x': () => json(200, {}) })
    ctx.responders[TOKEN_ROUTE] = () => json(503, {})
    ctx.advance(900_000)

    await expect(ctx.session.http.fetch('/api/x')).rejects.toBeInstanceOf(TokenRequestError)
    expect(ctx.session.isAuthenticated()).toBe(true)
  })

  it('取消订阅后不再通知', async () => {
    const ctx = setup({ '/api/x': () => json(401, {}) })
    const expired = vi.fn()
    ctx.session.onExpired(expired)()

    await ctx.session.http.fetch('/api/x')

    expect(expired).not.toHaveBeenCalled()
  })

  it('跨标签页续期在锁内进行', async () => {
    const storage = new MemoryStorage()
    const request = vi.fn((_name: string, callback: () => Promise<unknown>) => callback())
    const fetch = vi.fn(async (input: RequestInfo) =>
      String(input) === TOKEN_ROUTE ? json(200, tokenBody('a2', 'r2')) : json(200, {}),
    )
    let clock = 0
    const session = createAuthSession({
      fetch,
      storage,
      locks: { request } as unknown as Pick<LockManager, 'request'>,
      now: () => clock,
    })
    await session.signIn('13800138000', '123456')
    clock = 900_000

    await session.http.fetch('/api/x')

    expect(request).toHaveBeenCalledWith('mes.auth.refresh', expect.any(Function))
  })
})

describe('signOut', () => {
  it('清除本地令牌并吊销刷新令牌', async () => {
    const ctx = setup({
      [TOKEN_ROUTE]: () => json(200, tokenBody('a1', 'r1')),
      [REVOCATION_ROUTE]: () => new Response(null, { status: 200 }),
    })
    await ctx.session.signIn('13800138000', '123456')

    await ctx.session.signOut()

    expect(ctx.session.isAuthenticated()).toBe(false)
    expect(ctx.calls[1]?.url).toBe(REVOCATION_ROUTE)
    expect(ctx.form(ctx.calls[1])).toEqual({ token: 'r1', token_type_hint: 'refresh_token' })
  })

  it('吊销失败不影响本地退出；未登录时不发请求', async () => {
    const ctx = setup({
      [TOKEN_ROUTE]: () => json(200, tokenBody('a1', 'r1')),
      [REVOCATION_ROUTE]: () => Promise.reject(new TypeError('network')),
    })
    await ctx.session.signIn('13800138000', '123456')

    await expect(ctx.session.signOut()).resolves.toBeUndefined()
    await ctx.session.signOut()

    expect(ctx.session.isAuthenticated()).toBe(false)
    expect(ctx.calls).toHaveLength(2)
  })
})

describe('运营后台入口（OPS_AUTH_ENDPOINTS）', () => {
  it('登录、退出走 /ops-api 并使用 ops_sms_code 授权类型', async () => {
    const calls: { url: string; body: string }[] = []
    const fetch = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      calls.push({ url: String(input), body: typeof init?.body === 'string' ? init.body : '' })
      return String(input).endsWith('/token') ? json(200, tokenBody('a1', 'r1')) : json(200, {})
    })
    const storage = new MemoryStorage()
    const session = createAuthSession({
      fetch,
      storage,
      locks: null,
      endpoints: OPS_AUTH_ENDPOINTS,
      tokenStore: createStorageTokenStore(storage, 'mes.ops.session'),
    })

    await session.signIn('13800138000', '123456')
    expect(calls[0]?.url).toBe('/ops-api/auth/token')
    expect(new URLSearchParams(calls[0]?.body).get('grant_type')).toBe('ops_sms_code')
    // 令牌存在运营专用的键里，不与租户端会话混用
    expect(storage.getItem('mes.ops.session')).not.toBeNull()
    expect(storage.getItem(TOKEN_STORAGE_KEY)).toBeNull()

    await session.signOut()
    expect(calls[1]?.url).toBe('/ops-api/auth/revoke')
    expect(session.isAuthenticated()).toBe(false)
  })
})
