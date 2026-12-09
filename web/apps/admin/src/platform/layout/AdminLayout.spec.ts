import { createAppI18n } from '@mes/shared'
import { mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import AdminLayout from './AdminLayout.vue'

describe('AdminLayout', () => {
  it('标题来自资源键', async () => {
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [{ path: '/', component: { render: () => null } }],
    })
    await router.push('/')
    const i18n = createAppI18n()
    const wrapper = mount(AdminLayout, { global: { plugins: [ElementPlus, i18n, router] } })
    expect(wrapper.find('.admin-layout__title').text()).toBe(
      i18n.global.t('common.app.admin_title'),
    )
  })
})
