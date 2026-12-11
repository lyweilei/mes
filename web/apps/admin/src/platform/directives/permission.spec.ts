import { mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { nextTick, ref } from 'vue'
import { beforeEach, describe, expect, it } from 'vitest'

import { usePermissionStore } from '@/platform/permission/permission.store'

import { vPermission } from './permission'

function mountWith(value: ReturnType<typeof ref<string | string[]>>) {
  const pinia = createPinia()
  setActivePinia(pinia)
  const wrapper = mount(
    {
      directives: { permission: vPermission },
      setup: () => ({ value }),
      template: '<button v-permission="value">go</button>',
    },
    { global: { plugins: [pinia] } },
  )
  return { wrapper, store: usePermissionStore() }
}

const hidden = (w: ReturnType<typeof mountWith>['wrapper']) =>
  (w.element as HTMLElement).style.display === 'none'

describe('v-permission', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('权限未加载或没有权限时隐藏，有权限时显示，变化即时生效', async () => {
    const { wrapper, store } = mountWith(ref('a.b.c'))
    expect(hidden(wrapper)).toBe(true)

    store.apply({ isAdmin: false, codes: ['a.b.c'] })
    await nextTick()
    expect(hidden(wrapper)).toBe(false)

    store.reset()
    await nextTick()
    expect(hidden(wrapper)).toBe(true)
  })

  it('数组取值满足任意一项即显示；取值变化后重新判断', async () => {
    const value = ref<string | string[]>(['x.y.z', 'a.b.c'])
    const { wrapper, store } = mountWith(value)
    store.apply({ isAdmin: false, codes: ['a.b.c'] })
    await nextTick()
    expect(hidden(wrapper)).toBe(false)

    value.value = 'x.y.z'
    await nextTick()
    expect(hidden(wrapper)).toBe(true)
  })
})
