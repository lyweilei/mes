import { describe, expect, it } from 'vitest'

import {
  AuthClient,
  KernelClient,
  isProblemDetails,
  type FieldDefinitionDto,
  type ProblemDetails,
} from './index'

type Call = { url: string; init: RequestInit | undefined }

/** 记录请求并返回固定响应的 fetch 替身：客户端通过构造参数注入 fetch（FE-004 的请求封装也走这里） */
function fakeFetch(status: number, body?: unknown, contentType = 'application/json') {
  const calls: Call[] = []
  const http = {
    fetch(url: RequestInfo, init?: RequestInit): Promise<Response> {
      calls.push({ url: String(url), init })
      const payload = body === undefined ? null : JSON.stringify(body)
      return Promise.resolve(
        new Response(payload, { status, headers: { 'Content-Type': contentType } }),
      )
    },
  }
  return { http, calls }
}

const problem: ProblemDetails = {
  type: 'about:blank',
  status: 404,
  code: 'common.resource.not_found',
  messageKey: 'error.common.resource.not_found',
  traceId: '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01',
}

describe('生成的客户端', () => {
  it('按路由模板拼接地址并解析响应', async () => {
    const field: FieldDefinitionDto = { key: 'ext.color', source: 'custom', type: 'text' }
    const { http, calls } = fakeFetch(200, field)
    const client = new KernelClient('/base', http)

    const result = await client.getField('material', 'ext.color')

    expect(result).toEqual(field)
    expect(calls).toHaveLength(1)
    expect(calls[0]?.url).toBe('/base/api/kernel/business-objects/material/fields/ext.color')
    expect(calls[0]?.init?.method).toBe('GET')
  })

  it('路径参数会做 URL 编码', async () => {
    const { http, calls } = fakeFetch(200, [])
    await new KernelClient('', http).listFields('a/b')

    expect(calls[0]?.url).toBe('/api/kernel/business-objects/a%2Fb/fields')
  })

  it('请求体按 JSON 发送', async () => {
    const { http, calls } = fakeFetch(200, { resendAfterSeconds: 60, expiresInSeconds: 300 })

    const sent = await new AuthClient('', http).sendSmsCode({ phone: '13800138000' })

    expect(sent.resendAfterSeconds).toBe(60)
    expect(calls[0]?.init?.method).toBe('POST')
    expect(calls[0]?.init?.body).toBe(JSON.stringify({ phone: '13800138000' }))
  })

  it('204 无响应体时正常结束', async () => {
    const { http } = fakeFetch(204)

    await expect(
      new KernelClient('', http).deleteCustomField('material', 'ext.color'),
    ).resolves.toBeUndefined()
  })

  it('错误状态码抛出 ProblemDetails，可按 code 分支', async () => {
    const { http } = fakeFetch(404, problem, 'application/problem+json')

    const error: unknown = await new KernelClient('', http)
      .getField('material', 'ext.missing')
      .catch((e: unknown) => e)

    expect(isProblemDetails(error)).toBe(true)
    if (isProblemDetails(error)) {
      expect(error.code).toBe('common.resource.not_found')
    }
  })
})

describe('isProblemDetails', () => {
  it.each([null, undefined, 'error', 404, new Error('x'), { ...problem, code: 1 }])(
    '非 ProblemDetails：%s',
    (value) => {
      expect(isProblemDetails(value)).toBe(false)
    },
  )

  it('识别 ProblemDetails', () => {
    expect(isProblemDetails(problem)).toBe(true)
  })
})
