import { describe, expect, it, vi } from 'vitest'

import { createLookup } from './lookup'

const result = { items: [{ id: 'x', label: 'X' }], total: 1, page: 1, pageSize: 20 }

function fakeHttp(response: Response = Response.json(result)) {
  return { fetch: vi.fn(() => Promise.resolve(response)) }
}

describe('createLookup', () => {
  it('GET 同源地址，带分页、关键字与附加参数（数组重复同名）', async () => {
    const http = fakeHttp()
    const out = await createLookup(http)('/api/basedata/materials/lookup', {
      keyword: '轴',
      page: 2,
      pageSize: 10,
      extra: { materialType: ['a', 'b'] },
    })
    expect(out).toEqual(result)
    const [url, init] = http.fetch.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toBe(
      '/api/basedata/materials/lookup?keyword=%E8%BD%B4&page=2&pageSize=10&materialType=a&materialType=b',
    )
    expect(init.method).toBe('GET')
  })

  it.each(['https://evil.example/api/x', '//evil.example/api/x', '/other/x', '/api/../x', 'api/x'])(
    '拒绝非同源 /api/ 地址 %s',
    async (url) => {
      const http = fakeHttp()
      await expect(
        createLookup(http)(url, { keyword: '', page: 1, pageSize: 20 }),
      ).rejects.toThrow()
      expect(http.fetch).not.toHaveBeenCalled()
    },
  )

  it('失败时抛出 ProblemDetails 响应体', async () => {
    const problem = { status: 403, code: 'common.permission.denied' }
    const http = fakeHttp(Response.json(problem, { status: 403 }))
    await expect(
      createLookup(http)('/api/basedata/units/lookup', { keyword: '', page: 1, pageSize: 20 }),
    ).rejects.toEqual(problem)
  })
})
