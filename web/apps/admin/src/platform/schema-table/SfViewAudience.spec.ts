import { createAppI18n } from '@mes/shared'
import { mount, flushPromises } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { defineComponent, ref } from 'vue'
import { expect, it, vi } from 'vitest'
import { API_CLIENTS } from '@/platform/api/api-clients'
import { useShellStore } from '@/platform/layout/shell.store'
import { usePermissionStore } from '@/platform/permission/permission.store'
import SfViewAudience from './SfViewAudience.vue'

it('所有人与多选互斥，部门成员去重，搜索保留已有选择', async () => {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: true, codes: [] })
  useShellStore().user = { userId: 'a', tenantId: 't', phone: '' }
  const basedata = {
    getUserNames: vi.fn(async () => ({ items: [{ id: 'a', name: 'Alice' }] })),
    listDepartments: vi.fn(async () => ({
      items: [
        { id: 'd1', name: 'A' },
        { id: 'd2', name: 'B' },
      ],
    })),
    queryUsers: vi.fn(async () => ({
      pageSize: 100,
      total: 2,
      items: [
        { id: 'a', values: { name: 'Alice', departmentIds: ['d1', 'd2'] } },
        { id: 'b', values: { name: 'Bob', departmentIds: ['d2'] } },
      ],
    })),
  }
  const wrapper = mount(
    defineComponent({
      components: { SfViewAudience },
      setup() {
        return { ids: ref<string[] | null>(null) }
      },
      template: '<SfViewAudience v-model="ids"/>',
    }),
    {
      attachTo: document.body,
      global: {
        plugins: [pinia, ElementPlus, createAppI18n()],
        provide: { [API_CLIENTS]: { basedata } },
      },
    },
  )
  const click = async (selector: string) => {
    const node = document.querySelector<HTMLElement>(selector)
    expect(node, selector).toBeTruthy()
    node!.click()
    await flushPromises()
  }
  try {
    await wrapper.get('.audience').trigger('click')
    await vi.waitFor(() => expect(document.querySelectorAll('.department')).toHaveLength(2))
    await click('.department button')
    await click('[data-member="a"] input')
    expect(wrapper.vm.ids).toEqual(['a'])
    const input = document.querySelector<HTMLInputElement>('.audience-list .el-input input')!
    input.value = 'Bob'
    input.dispatchEvent(new Event('input', { bubbles: true }))
    await flushPromises()
    await click('[data-member="b"] input')
    expect(wrapper.vm.ids).toEqual(['a', 'b'])
    await click('.everyone input')
    expect(wrapper.vm.ids).toBeNull()
    expect(wrapper.findAll('.el-tag')).toHaveLength(1)
  } finally {
    wrapper.unmount()
  }
})
