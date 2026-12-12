import { describe, expect, it } from 'vitest'

import { createPermissions } from './permissions'

describe('createPermissions', () => {
  it('未加载时没有任何权限，加载后按码判断', () => {
    const p = createPermissions()
    expect(p.can('a.b.c')).toBe(false)
    p.apply({ isAdmin: false, codes: ['a.b.c'] })
    expect(p.can('a.b.c')).toBe(true)
    expect(p.can('x')).toBe(false)
    expect(p.canAny(['x', 'a.b.c'])).toBe(true)
    expect(p.canAny('x')).toBe(false)
  })

  it('管理员隐含全部权限，重置后清空', () => {
    const p = createPermissions()
    p.apply({ isAdmin: true, codes: [] })
    expect(p.can('anything')).toBe(true)
    p.reset()
    expect(p.can('anything')).toBe(false)
  })
})
