import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { describe, expect, it, vi } from 'vitest'

import { usePermissionStore } from '@/platform/permission/permission.store'

import SfStatusActions from './SfStatusActions.vue'
import SfStatusTag from './SfStatusTag.vue'
import { createActionsCache, stateTagType } from './state-actions'

const i18n = createAppI18n()

const submit = { action: 'submit', to: 'in_review', permissionCode: 'basedata.bom.submit' }
const deactivate = {
  action: 'deactivate',
  to: 'inactive',
  permissionCode: 'basedata.bom.deactivate',
}

function setup(
  props: Record<string, unknown>,
  codes: string[],
): ReturnType<typeof mount<typeof SfStatusActions>> {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: false, codes })
  return mount(SfStatusActions, {
    props: { objectCode: 'basedata.bom', state: 'draft', ...props } as never,
    global: { plugins: [pinia, i18n, ElementPlus] },
  })
}

describe('SfStatusActions', () => {
  it('只显示有权限的动作，文案取 action.* 资源键', async () => {
    const wrapper = setup({ load: () => Promise.resolve([submit, deactivate]) }, [
      'basedata.bom.submit',
    ])
    await flushPromises()
    const buttons = wrapper.findAll('button')
    expect(buttons).toHaveLength(1)
    expect(buttons[0]!.text()).toBe(i18n.global.t('action.basedata.bom.submit'))
  })

  it('点击抛出 run 事件；handled 之外的动作不显示', async () => {
    const wrapper = setup(
      { load: () => Promise.resolve([submit, deactivate]), handled: ['submit'] },
      ['basedata.bom.submit', 'basedata.bom.deactivate'],
    )
    await flushPromises()
    expect(wrapper.findAll('button')).toHaveLength(1)
    await wrapper.find('[data-action="submit"]').trigger('click')
    expect(wrapper.emitted('run')).toEqual([['submit']])
  })

  it('状态变化后重新取动作；取动作失败时不显示按钮', async () => {
    const load = vi.fn().mockResolvedValueOnce([submit]).mockRejectedValueOnce(new Error('x'))
    const wrapper = setup({ load }, ['basedata.bom.submit'])
    await flushPromises()
    expect(wrapper.findAll('button')).toHaveLength(1)
    await wrapper.setProps({ state: 'in_review' })
    await flushPromises()
    expect(load).toHaveBeenCalledTimes(2)
    expect(wrapper.findAll('button')).toHaveLength(0)
  })
})

describe('SfStatusActions 重试', () => {
  it('加载失败后父页面换了 load（如列表刷新）会重试；成功后换 load 不重复请求', async () => {
    const failing = vi.fn().mockRejectedValue(new Error('x'))
    const wrapper = setup({ load: failing }, ['basedata.bom.submit'])
    await flushPromises()
    expect(wrapper.findAll('button')).toHaveLength(0)

    const ok = vi.fn().mockResolvedValue([submit])
    await wrapper.setProps({ load: ok })
    await flushPromises()
    expect(ok).toHaveBeenCalledTimes(1)
    expect(wrapper.findAll('button')).toHaveLength(1)

    const again = vi.fn().mockResolvedValue([submit])
    await wrapper.setProps({ load: again })
    await flushPromises()
    expect(again).not.toHaveBeenCalled()
  })
})

describe('createActionsCache', () => {
  it('同对象同状态只请求一次，失败后可重试', async () => {
    const cache = createActionsCache()
    const loader = vi.fn().mockResolvedValue([submit])
    await cache.load('o', 'draft', loader)
    await cache.load('o', 'draft', loader)
    await cache.load('o', 'active', loader)
    expect(loader).toHaveBeenCalledTimes(2)

    const failing = vi.fn().mockRejectedValueOnce(new Error('x')).mockResolvedValue([])
    await expect(cache.load('p', 'draft', failing)).rejects.toThrow()
    await flushPromises()
    await expect(cache.load('p', 'draft', failing)).resolves.toEqual([])
  })
})

describe('SfStatusTag', () => {
  it('显示 state.* 资源键文案，缺失时回退状态代码', () => {
    const global = { plugins: [i18n, ElementPlus] }
    const known = mount(SfStatusTag, {
      props: { objectCode: 'basedata.bom', state: 'active' },
      global,
    })
    expect(known.text()).toBe(i18n.global.t('state.basedata.bom.active'))
    const unknown = mount(SfStatusTag, {
      props: { objectCode: 'basedata.bom', state: 'zzz' },
      global,
    })
    expect(unknown.text()).toBe('zzz')
  })

  it('默认配色与覆盖', () => {
    expect(stateTagType('in_review')).toBe('warning')
    expect(stateTagType('unknown')).toBe('info')
    expect(stateTagType('draft', { draft: 'danger' })).toBe('danger')
  })
})
