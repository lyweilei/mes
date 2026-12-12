import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it } from 'vitest'

import UserMenu from './UserMenu.vue'
import { maskPhone } from './user-display'

describe('UserMenu', () => {
  it('点击「退出登录」发出 logout', async () => {
    const wrapper = mount(UserMenu, {
      props: { user: { userId: 'u', tenantId: 't', phone: '13800138000' } },
      global: { plugins: [ElementPlus, createAppI18n()] },
      attachTo: document.body,
    })
    await wrapper.find('.user-menu__trigger').trigger('click')
    await flushPromises()
    document.querySelector<HTMLElement>('.user-menu__logout')?.click()

    expect(wrapper.emitted('logout')).toHaveLength(1)
    wrapper.unmount()
  })

  it('点击「个人中心」发出 profile', async () => {
    const wrapper = mount(UserMenu, {
      props: { user: { userId: 'u', tenantId: 't', phone: '13800138000' } },
      global: { plugins: [ElementPlus, createAppI18n()] },
      attachTo: document.body,
    })
    await wrapper.find('.user-menu__trigger').trigger('click')
    await flushPromises()
    document.querySelector<HTMLElement>('.user-menu__profile')?.click()

    expect(wrapper.emitted('profile')).toHaveLength(1)
    wrapper.unmount()
  })

  it('未加载用户时不显示名称', () => {
    const wrapper = mount(UserMenu, {
      props: { user: null },
      global: { plugins: [ElementPlus, createAppI18n()] },
    })
    expect(wrapper.find('.user-menu__name').text()).toBe('')
  })
})

describe('maskPhone', () => {
  it.each([
    ['13800138000', '138****8000'],
    ['12345', '12345'],
  ])('%s → %s', (input, expected) => {
    expect(maskPhone(input)).toBe(expected)
  })
})
