import type { ProblemDetails } from '@mes/api-client'
import { createPinia, setActivePinia } from 'pinia'
import { describe, expect, it, vi } from 'vitest'
import { createApp, defineComponent, h } from 'vue'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { useShellStore } from '@/platform/layout/shell.store'

import { DEPARTMENT_REQUIRED, useSubmitWithDepartment } from './useSubmitWithDepartment'

const required = {
  code: DEPARTMENT_REQUIRED,
  messageKey: `error.${DEPARTMENT_REQUIRED}`,
  title: '',
  status: 422,
  traceId: 'tr',
} as unknown as ProblemDetails

function setup(getUser: () => Promise<unknown>) {
  const pinia = createPinia()
  setActivePinia(pinia)
  useShellStore().user = { userId: 'u-1', tenantId: 't', phone: '1' }
  const api = {
    basedata: {
      listDepartments: vi.fn(() =>
        Promise.resolve({
          items: [
            { id: 'd1', name: '一部' },
            { id: 'd2', name: '二部' },
            { id: 'd3', name: '三部' },
          ],
        }),
      ),
      getUser: vi.fn(getUser),
    },
  }
  let result!: ReturnType<typeof useSubmitWithDepartment>
  createApp(
    defineComponent({
      setup() {
        result = useSubmitWithDepartment()
        return () => h('div')
      },
    }),
  )
    .use(pinia)
    .provide(API_CLIENTS, api as unknown as ApiClients)
    .mount(document.createElement('div'))
  return result
}

describe('useSubmitWithDepartment', () => {
  it('不需要选部门时直接返回结果', async () => {
    const pick = setup(() => Promise.resolve({ departmentIds: ['d1'] }))
    const call = vi.fn(() => Promise.resolve('ok'))
    expect(await pick.submit(call)).toBe('ok')
    expect(call).toHaveBeenCalledOnce()
    expect(pick.open.value).toBe(false)
  })

  it('属于多个部门时只列出所属部门，选定后带部门重试', async () => {
    const pick = setup(() => Promise.resolve({ departmentIds: ['d1', 'd3'] }))
    const call = vi.fn((departmentId?: string) =>
      departmentId ? Promise.resolve(`ok:${departmentId}`) : Promise.reject(required),
    )
    const pending = pick.submit(call)
    await vi.waitFor(() => expect(pick.open.value).toBe(true))
    expect(pick.options.value.map((d) => d.id)).toEqual(['d1', 'd3'])
    pick.choose('d3')
    expect(await pending).toBe('ok:d3')
  })

  it('取消选择返回 null，不再提交', async () => {
    const pick = setup(() => Promise.resolve({ departmentIds: ['d1'] }))
    const call = vi.fn(() => Promise.reject(required))
    const pending = pick.submit(call)
    await vi.waitFor(() => expect(pick.open.value).toBe(true))
    pick.choose(null)
    expect(await pending).toBeNull()
    expect(call).toHaveBeenCalledOnce()
  })

  it('取不到用户资料时退回全部部门；其他错误原样抛出', async () => {
    const pick = setup(() => Promise.reject(new Error('403')))
    const pending = pick.submit(() => Promise.reject(required))
    await vi.waitFor(() => expect(pick.open.value).toBe(true))
    expect(pick.options.value).toHaveLength(3)
    pick.choose(null)
    await pending

    const other = { ...required, code: 'x.y' }
    await expect(pick.submit(() => Promise.reject(other))).rejects.toBe(other)
  })
})
