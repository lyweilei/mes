import type { OperatorAccountDto } from '@mes/api-client'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it } from 'vitest'

import { useShellStore } from './shell.store'

const operator = (role: string): OperatorAccountDto => ({
  id: role,
  phone: '13800138000',
  name: role,
  role,
  isEnabled: true,
  createdAt: '2026-12-01T08:00:00Z',
  updatedAt: '2026-12-01T08:00:00Z',
})

function deferred() {
  let resolve!: (value: OperatorAccountDto) => void
  let reject!: (reason: unknown) => void
  const promise = new Promise<OperatorAccountDto>((res, rej) => {
    resolve = res
    reject = rej
  })
  return { promise, resolve, reject }
}

const apiOf = (getCurrentOperator: () => Promise<OperatorAccountDto>) => ({
  auth: { getCurrentOperator },
})

describe('useShellStore', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('加载成功后记录账号与角色', async () => {
    const shell = useShellStore()
    await shell.load(apiOf(() => Promise.resolve(operator('super_admin'))) as never)
    expect(shell.status).toBe('ready')
    expect(shell.isSuperAdmin).toBe(true)
  })

  it('加载失败时进入 error，可再次加载', async () => {
    const shell = useShellStore()
    await shell.load(apiOf(() => Promise.reject(new TypeError('failed'))) as never)
    expect(shell.status).toBe('error')
    await shell.load(apiOf(() => Promise.resolve(operator('operator'))) as never)
    expect(shell.status).toBe('ready')
    expect(shell.isSuperAdmin).toBe(false)
  })

  it('reset 之后返回的在途响应不会写回上一个账号', async () => {
    const shell = useShellStore()
    const pending = deferred()
    const loading = shell.load(apiOf(() => pending.promise) as never)
    shell.reset()
    pending.resolve(operator('operator'))
    await loading

    expect(shell.operator).toBeNull()
    expect(shell.status).toBe('idle')
  })

  it('reset 之后返回的在途失败也不改变状态', async () => {
    const shell = useShellStore()
    const pending = deferred()
    const loading = shell.load(apiOf(() => pending.promise) as never)
    shell.reset()
    pending.reject(new TypeError('failed'))
    await loading

    expect(shell.status).toBe('idle')
  })

  it('较早发出的加载后返回，不覆盖最新一次加载', async () => {
    const shell = useShellStore()
    const first = deferred()
    const second = deferred()
    const a = shell.load(apiOf(() => first.promise) as never)
    const b = shell.load(apiOf(() => second.promise) as never)
    second.resolve(operator('super_admin'))
    await b
    first.resolve(operator('operator'))
    await a

    expect(shell.isSuperAdmin).toBe(true)
  })
})
