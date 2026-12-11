import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it } from 'vitest'

import { usePermissionStore } from './permission.store'

describe('usePermissionStore', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('未加载时没有任何权限', () => {
    expect(usePermissionStore().can('a.b.c')).toBe(false)
  })

  it('按权限码判断；租户管理员拥有全部权限', () => {
    const store = usePermissionStore()
    store.apply({ isAdmin: false, codes: ['a.b.c'] })
    expect(store.can('a.b.c')).toBe(true)
    expect(store.can('a.b.d')).toBe(false)

    store.apply({ isAdmin: true, codes: [] })
    expect(store.can('x.y.z')).toBe(true)
  })

  it('canAny 满足任意一项即可；reset 后清空', () => {
    const store = usePermissionStore()
    store.apply({ isAdmin: false, codes: ['a.b.c'] })
    expect(store.canAny(['x.y.z', 'a.b.c'])).toBe(true)
    expect(store.canAny(['x.y.z'])).toBe(false)

    store.reset()
    expect(store.can('a.b.c')).toBe(false)
  })
})
