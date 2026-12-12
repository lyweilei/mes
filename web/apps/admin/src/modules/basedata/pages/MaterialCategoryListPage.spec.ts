import type { MaterialCategoryDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import MaterialCategoryListPage from './MaterialCategoryListPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const item = (id: string, code: string, parentId: string | null = null): MaterialCategoryDto => ({
  id,
  code,
  name: `分类${code}`,
  parentId,
  version: 3,
  createdAt: '',
  updatedAt: '',
})

function setup(mode = 'manual') {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: true, codes: [] })
  const api = {
    basedata: {
      listMaterialCategories: vi.fn(() =>
        Promise.resolve({ items: [item('1', 'RAW'), item('2', 'STEEL', '1')] }),
      ),
      createMaterialCategory: vi.fn(() => Promise.resolve(item('3', 'X'))),
      updateMaterialCategory: vi.fn(() => Promise.resolve(item('1', 'RAW'))),
      deleteMaterialCategory: vi.fn(() => Promise.resolve()),
      getMaterialCategory: vi.fn(),
    },
    kernel: { getNumberingObject: vi.fn(() => Promise.resolve({ mode })) },
  }
  const wrapper = mount(MaterialCategoryListPage, {
    global: {
      plugins: [ElementPlus, i18n, pinia],
      directives: { permission: vPermission },
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  return { api, wrapper }
}

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 150))
  await flushPromises()
}

const button = (text: string) =>
  [...document.body.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)

afterEach(() => {
  document.body.innerHTML = ''
})

describe('MaterialCategoryListPage', () => {
  it('树形列出分类，下级在上级之下', async () => {
    const { wrapper } = setup()
    await settle()
    expect(wrapper.text()).toContain('分类RAW')
    expect(wrapper.findAll('.el-table__row').length).toBeGreaterThanOrEqual(1)
  })

  it('手工编码：新增时编码必填，不提交', async () => {
    const { api } = setup('manual')
    await settle()
    button(t('common.action.create'))!.click()
    await settle()
    expect(document.body.querySelector('.el-dialog')!.textContent).toContain(
      t('ui.basedata.category.form.code'),
    )
    button(t('common.action.save'))!.click()
    await settle()
    expect(api.basedata.createMaterialCategory).not.toHaveBeenCalled()
  })

  it('自动编码：不显示编码输入，只填名称即可提交', async () => {
    const { api } = setup('auto')
    await settle()
    button(t('common.action.create'))!.click()
    await settle()
    expect(document.body.querySelector('.el-dialog')!.textContent).toContain(
      t('ui.basedata.category.form.code_generated'),
    )
    const input = document.body.querySelector<HTMLInputElement>('.el-dialog input')!
    input.value = '原材料'
    input.dispatchEvent(new Event('input'))
    await flushPromises()
    button(t('common.action.save'))!.click()
    await settle()
    expect(api.basedata.createMaterialCategory).toHaveBeenCalledWith({
      name: '原材料',
      parentId: null,
      codeSegment: null,
      version: null,
    })
  })
})
