import listSample from '@contracts/material.list.json'
import responseSample from '@contracts/material.query-response.json'
import { createAppI18n, type ListQueryResponse, type ListSchema } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, describe, expect, it, vi } from 'vitest'
import * as VxeTable from 'vxe-table'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import MaterialListPage from './MaterialListPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t
const schema = listSample as unknown as ListSchema
const response = responseSample as unknown as ListQueryResponse
const firstRow = response.items[0]!

function fakeApi() {
  return {
    kernel: {
      getListSchema: vi.fn(() => Promise.resolve(schema)),
      getFormSchema: vi.fn(),
      listListViews: vi.fn(() => Promise.resolve([])),
    },
    basedata: {
      queryMaterials: vi.fn(() => Promise.resolve(response)),
      exportMaterials: vi.fn(() =>
        Promise.resolve({ data: new Blob(['x']), status: 200, fileName: 'm.xlsx' }),
      ),
      deleteMaterial: vi.fn(() => Promise.resolve()),
      getMaterial: vi.fn(),
    },
  }
}

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 100))
  await flushPromises()
}

function mountPage(api = fakeApi()) {
  const wrapper = mount(MaterialListPage, {
    global: {
      plugins: [ElementPlus, VxeTable, i18n, createPinia()],
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  return { wrapper, api }
}

function clickButton(text: string, root: ParentNode = document.body, index = 0) {
  const buttons = [...root.querySelectorAll('button')].filter((b) => b.textContent?.trim() === text)
  const button = buttons[index]
  if (!button) {
    throw new Error(`button ${text} not found`)
  }
  button.click()
}

afterEach(() => {
  document.body.innerHTML = ''
  vi.restoreAllMocks()
})

describe('MaterialListPage', () => {
  it('取物料列表 Schema，表格经物料查询接口取数', async () => {
    const { wrapper, api } = mountPage()
    await settle()
    expect(api.kernel.getListSchema).toHaveBeenCalledWith('basedata.material')
    expect(api.basedata.queryMaterials).toHaveBeenCalledWith(
      expect.objectContaining({ page: 1, pageSize: schema.defaultPageSize }),
    )
    expect(wrapper.text()).toContain(String(firstRow.values.code))
  })

  it('Schema 加载失败时显示重试，重试成功后渲染表格', async () => {
    const api = fakeApi()
    api.kernel.getListSchema.mockRejectedValueOnce(new TypeError('Failed to fetch'))
    const { wrapper } = mountPage(api)
    await settle()
    expect(wrapper.text()).toContain(t('ui.basedata.material.schema_failed'))
    expect(document.body.textContent).toContain(t('common.error.network'))

    await wrapper.find('.el-result button').trigger('click')
    await settle()
    expect(api.kernel.getListSchema).toHaveBeenCalledTimes(2)
    expect(wrapper.find('.sf-table').exists()).toBe(true)
  })

  it('导出把文件交给浏览器下载', async () => {
    URL.createObjectURL = vi.fn(() => 'blob:test')
    URL.revokeObjectURL = vi.fn()
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {})
    const { wrapper, api } = mountPage()
    await settle()
    await wrapper.find('.sf-table__export').trigger('click')
    await settle()
    expect(api.basedata.exportMaterials).toHaveBeenCalledTimes(1)
    expect(click).toHaveBeenCalledTimes(1)
  })

  it('删除：确认后调用删除接口并刷新列表', async () => {
    const { api } = mountPage()
    await settle()
    clickButton(t('common.action.delete'))
    await settle()
    const box = document.body.querySelector('.el-message-box')!
    expect(box.textContent).toContain(
      t('ui.basedata.material.delete_confirm', { code: String(firstRow.values.code) }),
    )
    clickButton(t('common.action.delete'), box)
    await settle()
    expect(api.basedata.deleteMaterial).toHaveBeenCalledWith(firstRow.id)
    expect(api.basedata.queryMaterials).toHaveBeenCalledTimes(2)
  })

  it('删除时取消确认不调用接口', async () => {
    const { api } = mountPage()
    await settle()
    clickButton(t('common.action.delete'))
    await settle()
    clickButton(t('common.action.cancel'), document.body.querySelector('.el-message-box')!)
    await settle()
    expect(api.basedata.deleteMaterial).not.toHaveBeenCalled()
  })
})

describe('MaterialListPage 按钮级权限（QA-101）', () => {
  function mountWith(codes: string[], isAdmin = false) {
    const pinia = createPinia()
    setActivePinia(pinia)
    usePermissionStore().apply({ isAdmin, codes })
    const api = fakeApi()
    mount(MaterialListPage, {
      global: {
        plugins: [ElementPlus, VxeTable, i18n, pinia],
        directives: { permission: vPermission },
        provide: { [API_CLIENTS]: api as unknown as ApiClients },
      },
      attachTo: document.body,
    })
    return api
  }

  // v-permission 用 display:none 隐藏，所以只算仍然可见的按钮
  const buttonTexts = () =>
    [...document.body.querySelectorAll('button')]
      .filter((b) => b.style.display !== 'none')
      .map((b) => b.textContent?.trim())
  const actions = () => [
    t('common.action.create'),
    t('common.action.edit'),
    t('common.action.delete'),
    t('ui.kernel.audit.record_title'),
  ]

  it('只有查看权限：新增 / 修改 / 删除 / 变更记录按钮都不显示', async () => {
    mountWith(['basedata.material.view'])
    await settle()
    for (const text of actions()) {
      expect(buttonTexts()).not.toContain(text)
    }
  })

  it('有新增和修改、没有删除：只显示对应的按钮', async () => {
    mountWith(['basedata.material.view', 'basedata.material.create', 'basedata.material.update'])
    await settle()
    expect(buttonTexts()).toContain(t('common.action.create'))
    expect(buttonTexts()).toContain(t('common.action.edit'))
    expect(buttonTexts()).not.toContain(t('common.action.delete'))
    expect(buttonTexts()).not.toContain(t('ui.kernel.audit.record_title'))
  })

  it('打印入口随查看权限显示，没有勾选时不可点（FE-306）', async () => {
    mountWith(['basedata.material.view'])
    await settle()
    const print = [...document.body.querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === t('ui.kernel.print.entry'),
    )
    expect(print).toBeDefined()
    expect(print!.disabled).toBe(true)
  })

  it('没有查看权限：不显示打印入口（FE-306）', async () => {
    mountWith(['basedata.material.create'])
    await settle()
    // v-permission 挂在组件根节点（外层 span）上，隐藏的是它而不是里面的按钮
    const root = document.body.querySelector<HTMLElement>('.print-button')
    expect(root?.style.display).toBe('none')
  })

  it('租户管理员显示全部按钮', async () => {
    mountWith([], true)
    await settle()
    for (const text of actions()) {
      expect(buttonTexts()).toContain(text)
    }
  })
})

describe('MaterialListPage 启用 / 停用（状态机，ADR 0092）', () => {
  function mountWithActions(codes: string[]) {
    const pinia = createPinia()
    setActivePinia(pinia)
    usePermissionStore().apply({ isAdmin: false, codes })
    const base = fakeApi()
    const api = {
      ...base,
      basedata: {
        ...base.basedata,
        getMaterialActionsByStatus: vi.fn((status: string) =>
          Promise.resolve(
            status === 'active'
              ? [{ action: 'disable', to: 'disabled', permissionCode: 'basedata.material.update' }]
              : [{ action: 'enable', to: 'active', permissionCode: 'basedata.material.update' }],
          ),
        ),
        getMaterial: vi.fn(() => Promise.resolve({ id: firstRow.id, version: 7, values: {} })),
        enableMaterial: vi.fn(() => Promise.resolve({})),
        disableMaterial: vi.fn(() => Promise.resolve({})),
      },
    }
    mount(MaterialListPage, {
      global: {
        plugins: [ElementPlus, VxeTable, i18n, pinia],
        directives: { permission: vPermission },
        provide: { [API_CLIENTS]: api as unknown as ApiClients },
      },
      attachTo: document.body,
    })
    return api
  }

  const visibleTexts = () =>
    [...document.body.querySelectorAll('button')]
      .filter((b) => b.style.display !== 'none')
      .map((b) => b.textContent?.trim())

  it('按行状态显示动作：启用的行可停用，草稿 / 停用的行可启用；按状态只取一次动作清单', async () => {
    const api = mountWithActions(['basedata.material.view', 'basedata.material.update'])
    await settle()
    expect(visibleTexts()).toContain(t('action.basedata.material.disable'))
    expect(visibleTexts()).toContain(t('action.basedata.material.enable'))
    const statuses = api.basedata.getMaterialActionsByStatus.mock.calls.map((call) => call[0])
    expect(new Set(statuses).size).toBe(statuses.length)
  })

  it('没有修改权限时不显示启用 / 停用', async () => {
    mountWithActions(['basedata.material.view'])
    await settle()
    expect(visibleTexts()).not.toContain(t('action.basedata.material.disable'))
    expect(visibleTexts()).not.toContain(t('action.basedata.material.enable'))
  })

  it('停用：确认后以最新版本号调用接口并刷新列表', async () => {
    const api = mountWithActions(['basedata.material.view', 'basedata.material.update'])
    await settle()
    clickButton(t('action.basedata.material.disable'))
    await settle()
    const box = document.body.querySelector('.el-message-box')!
    expect(box.textContent).toContain(
      t('ui.basedata.material.confirm.disable', { code: String(firstRow.values.code) }),
    )
    clickButton(t('common.action.confirm'), box)
    await settle()
    expect(api.basedata.getMaterial).toHaveBeenCalledWith(firstRow.id)
    expect(api.basedata.disableMaterial).toHaveBeenCalledWith(firstRow.id, { version: 7 })
    expect(api.basedata.queryMaterials).toHaveBeenCalledTimes(2)
  })

  it('取消确认不调用接口', async () => {
    const api = mountWithActions(['basedata.material.view', 'basedata.material.update'])
    await settle()
    clickButton(t('action.basedata.material.disable'))
    await settle()
    clickButton(t('common.action.cancel'), document.body.querySelector('.el-message-box')!)
    await settle()
    expect(api.basedata.disableMaterial).not.toHaveBeenCalled()
  })
})
