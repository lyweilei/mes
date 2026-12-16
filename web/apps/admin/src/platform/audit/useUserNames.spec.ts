import { describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { mount } from '@vue/test-utils'
import { defineComponent } from 'vue'

import { useUserNames } from './useUserNames'

function setup(getUserNames: ReturnType<typeof vi.fn>) {
  const api = { basedata: { getUserNames, getUser: vi.fn() } }
  let result!: ReturnType<typeof useUserNames>
  mount(
    defineComponent({
      setup() {
        result = useUserNames()
        return () => null
      },
    }),
    { global: { provide: { [API_CLIENTS]: api as unknown as ApiClients } } },
  )
  return { api, ...result }
}

const respond = (known: Record<string, string>) =>
  vi.fn((ids: string[]) =>
    Promise.resolve({
      items: ids.filter((id) => id in known).map((id) => ({ id, name: known[id] as string })),
    }),
  )

describe('useUserNames', () => {
  it('用批量接口解析，不调用需要用户查看权限的 getUser', async () => {
    const { api, names, resolve } = setup(respond({ u1: '张三', u2: '李四' }))
    await resolve(['u1', 'u2', 'u1', null, undefined])
    expect(api.basedata.getUserNames).toHaveBeenCalledTimes(1)
    expect(api.basedata.getUserNames).toHaveBeenCalledWith(['u1', 'u2'])
    expect(api.basedata.getUser).not.toHaveBeenCalled()
    expect(names.get('u1')).toBe('张三')
    expect(names.get('u2')).toBe('李四')
  })

  it('已缓存的不再请求；查不到的记空串且不重复请求', async () => {
    const { api, names, resolve } = setup(respond({ u1: '张三' }))
    await resolve(['u1', 'gone'])
    expect(names.get('gone')).toBe('')
    await resolve(['u1', 'gone'])
    expect(api.basedata.getUserNames).toHaveBeenCalledTimes(1)
  })

  it('超过 100 个 ID 分批请求', async () => {
    const ids = Array.from({ length: 230 }, (_, i) => `u${i}`)
    const { api, resolve } = setup(respond({}))
    await resolve(ids)
    const sizes = api.basedata.getUserNames.mock.calls.map(
      (call: unknown[]) => (call[0] as string[]).length,
    )
    expect(sizes).toEqual([100, 100, 30])
  })

  it('同时进行的 resolve 不重复请求同一个 ID，且都等到结果', async () => {
    const { api, names, resolve } = setup(respond({ u1: '张三' }))
    await Promise.all([resolve(['u1']), resolve(['u1'])])
    expect(api.basedata.getUserNames).toHaveBeenCalledTimes(1)
    expect(names.get('u1')).toBe('张三')
  })

  it('请求失败不缓存空名，resolve 不抛错，之后可重试', async () => {
    const getUserNames = vi
      .fn()
      .mockRejectedValueOnce(new Error('503'))
      .mockImplementation((ids: string[]) =>
        Promise.resolve({ items: ids.map((id) => ({ id, name: '张三' })) }),
      )
    const { names, resolve } = setup(getUserNames)
    await expect(resolve(['u1'])).resolves.toBeUndefined()
    expect(names.has('u1')).toBe(false)
    await resolve(['u1'])
    expect(getUserNames).toHaveBeenCalledTimes(2)
    expect(names.get('u1')).toBe('张三')
  })
})
