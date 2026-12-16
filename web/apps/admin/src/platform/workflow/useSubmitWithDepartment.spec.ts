import type { ProblemDetails } from '@mes/api-client'
import { createPinia } from 'pinia'
import { describe, expect, it, vi } from 'vitest'
import { createApp, defineComponent, h } from 'vue'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import { DEPARTMENT_REQUIRED, useSubmitWithDepartment } from './useSubmitWithDepartment'

const required = {
  code: DEPARTMENT_REQUIRED,
  messageKey: `error.${DEPARTMENT_REQUIRED}`,
  title: '',
  status: 422,
  traceId: 'tr',
} as unknown as ProblemDetails

function setup(listMyDepartments: () => Promise<unknown>) {
  const pinia = createPinia()
  const api = { basedata: { listMyDepartments: vi.fn(listMyDepartments) } }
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
  return { pick: result, api }
}

const mine = () =>
  Promise.resolve({
    items: [
      { id: 'd1', code: 'D1', name: '一部' },
      { id: 'd3', code: 'D3', name: '三部' },
    ],
  })

describe('useSubmitWithDepartment', () => {
  it('不需要选部门时直接返回结果，也不查询部门', async () => {
    const { pick, api } = setup(mine)
    const call = vi.fn(() => Promise.resolve('ok'))
    expect(await pick.submit(call)).toBe('ok')
    expect(call).toHaveBeenCalledOnce()
    expect(pick.open.value).toBe(false)
    expect(api.basedata.listMyDepartments).not.toHaveBeenCalled()
  })

  it('属于多个部门时只列出后端返回的所属部门，选定后带部门重试', async () => {
    const { pick } = setup(mine)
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
    const { pick } = setup(mine)
    const call = vi.fn(() => Promise.reject(required))
    const pending = pick.submit(call)
    await vi.waitFor(() => expect(pick.open.value).toBe(true))
    pick.choose(null)
    expect(await pending).toBeNull()
    expect(call).toHaveBeenCalledOnce()
  })

  it('取所属部门失败时不再退回全部部门，错误原样抛出', async () => {
    const failure = new Error('500')
    const { pick } = setup(() => Promise.reject(failure))
    await expect(pick.submit(() => Promise.reject(required))).rejects.toBe(failure)
    expect(pick.open.value).toBe(false)
  })

  it('没有可选的启用部门时不弹选择框，原错误抛出', async () => {
    const { pick } = setup(() => Promise.resolve({ items: [] }))
    await expect(pick.submit(() => Promise.reject(required))).rejects.toBe(required)
    expect(pick.open.value).toBe(false)
  })

  it('其他错误原样抛出', async () => {
    const { pick } = setup(mine)
    const other = { ...required, code: 'x.y' }
    await expect(pick.submit(() => Promise.reject(other))).rejects.toBe(other)
  })
})
