import type { MenuNode } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import SideMenu from './SideMenu.vue'

const blank = { render: () => null }

describe('SideMenu', () => {
  it('点击叶子菜单按其路由跳转；有文案的菜单显示文案', async () => {
    const i18n = createAppI18n()
    i18n.global.mergeLocaleMessage('zh-CN', { 'menu.basedata.material': 'M' })
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: '/', component: blank },
        { path: '/basedata/material', component: blank },
      ],
    })
    await router.push('/')
    const menus: MenuNode[] = [
      {
        code: 'basedata.material',
        titleKey: 'menu.basedata.material',
        route: '/basedata/material',
        children: [],
      },
    ]
    const wrapper = mount(SideMenu, {
      props: { menus, devLinks: [] },
      global: { plugins: [ElementPlus, i18n, router] },
    })

    const item = wrapper.findAll('.el-menu-item').find((w) => w.text() === 'M')
    expect(item).toBeDefined()
    await item?.trigger('click')
    await flushPromises()

    expect(router.currentRoute.value.path).toBe('/basedata/material')
    expect(wrapper.find('.el-sub-menu').exists()).toBe(false)
  })
})
