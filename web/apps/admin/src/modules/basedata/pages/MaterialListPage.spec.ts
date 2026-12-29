import formSample from '@contracts/material.form.json'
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
import { useShellStore } from '@/platform/layout/shell.store'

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
      listListViews: vi.fn(async (): Promise<unknown[]> => []),
      createListView: vi.fn(async (_object: string, body: Record<string, unknown>) => ({
        ...body,
        id: 'saved',
        editable: true,
        version: 1,
      })),
    },
    basedata: {
      queryMaterials: vi.fn(() => Promise.resolve(response)),
      exportMaterials: vi.fn(() =>
        Promise.resolve({ data: new Blob(['x']), status: 200, fileName: 'm.xlsx' }),
      ),
      deleteMaterial: vi.fn(() => Promise.resolve()),
      getMaterial: vi.fn(),
      updateMaterial: vi.fn(),
    },
  }
}

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 100))
  await flushPromises()
}

function mountPage(api = fakeApi(), userId?: string) {
  const pinia = createPinia()
  if (userId) useShellStore(pinia).user = { userId, tenantId: 'test', phone: '' }
  const wrapper = mount(MaterialListPage, {
    global: {
      plugins: [ElementPlus, VxeTable, i18n, pinia],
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

  it('物料通过视图标签、属性和常用字段组合查询，清空后恢复全部', async () => {
    const { wrapper, api } = mountPage()
    await settle()
    expect(wrapper.find('.sf-filter-panel__actions').exists()).toBe(false)
    expect(wrapper.find('.sf-table__views').exists()).toBe(false)
    expect(wrapper.get('.view-tab').text()).toContain(t('ui.kernel.schema_table.view.all'))
    expect(wrapper.get('.material-types span').text()).toBe('2')
    await wrapper.get('input[data-key="code"]').setValue('M-01')
    await wrapper.findAll('.material-types button')[1]!.trigger('click')
    await settle()
    expect(api.basedata.queryMaterials).toHaveBeenCalledWith(
      expect.objectContaining({
        page: 1,
        filters: [
          { field: 'code', operator: 'contains', value: 'M-01' },
          { field: 'materialType', operator: 'eq', value: 'self_made' },
        ],
      }),
    )
    api.basedata.queryMaterials.mockClear()
    await wrapper
      .get('.search-buttons button[title="' + t('ui.basedata.material.filter.clear') + '"]')
      .trigger('click')
    await settle()
    expect(api.basedata.queryMaterials).not.toHaveBeenCalled()
    expect(wrapper.get('.query-count').text()).toBe('1')
    await wrapper.get('.search-buttons .el-button--primary').trigger('click')
    await settle()
    expect(wrapper.find('.query-count').exists()).toBe(false)
    expect(api.basedata.queryMaterials).toHaveBeenCalledWith(
      expect.objectContaining({
        page: 1,
        pageSize: schema.defaultPageSize,
        filters: [{ field: 'materialType', operator: 'eq', value: 'self_made' }],
      }),
    )
    await wrapper.get('.filter-edge button').trigger('click')
    expect(wrapper.find('.sf-filter-panel__actions').exists()).toBe(false)
    const grid = wrapper.get('.material-search > .query-fields')
    expect(grid.findAll('[data-query]')).toHaveLength(
      schema.fields.filter((field) => field.filterable && field.operators?.length).length + 1,
    )
    expect(grid.find('[data-query="spec"]').exists()).toBe(true)
    expect(grid.find('.search-buttons').exists()).toBe(false)
    await wrapper.get('.view-tab button').trigger('click')
    expect(wrapper.find('[data-query="spec"]').exists()).toBe(false)
  })

  it('保存查询后重进页面叠加默认视图，同一字段的条件互不覆盖，清空查询保留视图', async () => {
    const api = fakeApi()
    const base = { field: 'code', operator: 'contains', value: 'M' }
    const extra = { ...base, value: '01' }
    api.kernel.listListViews.mockResolvedValue([
      {
        id: 'default',
        name: 'default',
        scope: 'personal',
        version: 1,
        columns: [],
        filters: [base],
        settings: { isDefault: true },
      },
    ])
    const first = mountPage(api, 'save-test').wrapper
    await settle()
    await first.get('input[data-key="code"]').setValue('01')
    await first
      .get('.search-buttons button[title="' + t('common.action.save') + '"]')
      .trigger('click')
    await settle()
    expect(first.get('.query-count').text()).toBe('1')
    expect(api.kernel.createListView).not.toHaveBeenCalled()
    first.unmount()
    api.basedata.queryMaterials.mockClear()
    const second = mountPage(api, 'save-test').wrapper
    await settle()
    expect(second.get<HTMLInputElement>('input[data-key="code"]').element.value).toBe('01')
    expect(api.basedata.queryMaterials).toHaveBeenLastCalledWith(
      expect.objectContaining({ filters: [base, extra] }),
    )
    await second
      .get('.search-buttons button[title="' + t('ui.basedata.material.filter.clear') + '"]')
      .trigger('click')
    await second.get('.search-buttons .el-button--primary').trigger('click')
    await settle()
    expect(api.basedata.queryMaterials).toHaveBeenLastCalledWith(
      expect.objectContaining({ filters: [base] }),
    )
    expect(second.find('.query-count').exists()).toBe(false)
    second.unmount()
    localStorage.removeItem(
      ['material-query-values', 'test', 'save-test', schema.listCode].join(':'),
    )
  })

  it('配置查询字段可搜索、隐藏和恢复，隐藏时清除该查询条件', async () => {
    const { wrapper, api } = mountPage()
    await settle()
    await wrapper.get('input[data-key="code"]').setValue('ABC')
    await wrapper.get('.search-buttons .el-button--primary').trigger('click')
    await settle()
    await wrapper.get('.query-settings').trigger('click')
    await settle()
    const spec = document.querySelector<HTMLButtonElement>('.query-list [data-field="spec"]')!
    const name = document.querySelector<HTMLButtonElement>('.query-list [data-field="name"]')!
    spec.dispatchEvent(new Event('dragstart'))
    name.dispatchEvent(new Event('drop'))
    await flushPromises()
    expect(wrapper.find('[data-query="name"]').exists()).toBe(false)
    await wrapper.get('input[data-key="spec"]').setValue('720')
    await wrapper.get('.search-buttons .el-button--primary').trigger('click')
    await settle()
    const input = document.querySelector<HTMLInputElement>('.query-config input')!
    input.value = t('field.basedata.material.code')
    input.dispatchEvent(new Event('input'))
    await flushPromises()
    expect(document.querySelectorAll('.query-list button')).toHaveLength(1)
    const button = document.querySelector<HTMLButtonElement>('.query-list [data-field="code"]')!
    button.click()
    await settle()
    expect(wrapper.find('[data-query="code"]').exists()).toBe(false)
    expect(wrapper.find('[data-query="spec"]').exists()).toBe(true)
    expect(api.basedata.queryMaterials).toHaveBeenLastCalledWith(
      expect.objectContaining({ filters: [{ field: 'spec', operator: 'contains', value: '720' }] }),
    )
    button.click()
    await settle()
    expect(wrapper.get<HTMLInputElement>('input[data-key="code"]').element.value).toBe('')
  })

  it('排序和行高独立保存，拖动改变优先级，清空排序后仍保留行高', async () => {
    const api = fakeApi()
    const { wrapper } = mountPage(api, 'sort-test')
    const click = async (selector: string) => {
      const node = document.querySelector<HTMLElement>(selector)
      expect(node, selector).toBeTruthy()
      node!.click()
      await settle()
    }
    await settle()
    await click('.sort-trigger')
    await click('.sort-picker .add-sort')
    await click('.sort-picker [data-sort="name"] .el-segmented__item:last-child')
    const line = (key: string) =>
      document.querySelector<HTMLElement>('.sort-picker [data-sort="' + key + '"]')!
    line('name').dispatchEvent(new Event('dragstart'))
    line('code').dispatchEvent(new Event('drop'))
    await settle()
    const sort = [
      { field: 'name', direction: 'desc' },
      { field: 'code', direction: 'asc' },
    ]
    expect(api.basedata.queryMaterials).toHaveBeenLastCalledWith(
      expect.objectContaining({ page: 1, sort }),
    )
    expect(wrapper.get('.sort-count').text()).toBe('2')
    api.basedata.queryMaterials.mockClear()
    for (const [level, pixels] of [
      [32, 31],
      [36, 66],
      [44, 119],
    ]) {
      await click('.height-trigger')
      await click('[data-height="' + level + '"]')
      expect(wrapper.get('.sf-table__grid').classes().includes('compact-rows')).toBe(pixels === 31)
      expect(wrapper.getComponent({ name: 'VxeTable' }).props('cellConfig')).toMatchObject({
        height: pixels,
      })
    }
    expect(api.basedata.queryMaterials).not.toHaveBeenCalled()
    wrapper.unmount()
    const restored = mountPage(api, 'sort-test').wrapper
    await settle()
    expect(api.basedata.queryMaterials).toHaveBeenLastCalledWith(expect.objectContaining({ sort }))
    await click('.sort-trigger')
    await click('.sort-picker [data-sort="name"] button')
    await click('.sort-picker [data-sort="code"] button')
    expect(restored.find('.sort-count').exists()).toBe(false)
    restored.unmount()
    const last = mountPage(api, 'sort-test').wrapper
    await settle()
    expect(last.find('.sort-count').exists()).toBe(false)
    await click('.height-trigger')
    expect(document.querySelector('[data-height="44"].chosen-height')).toBeTruthy()
    expect(last.getComponent({ name: 'VxeTable' }).props('cellConfig')).toMatchObject({
      height: 119,
    })
    last.unmount()
    for (const key of ['height', 'sort'])
      localStorage.removeItem(
        ['table-columns', 'test', 'sort-test', schema.listCode, 'builtin', key].join(':'),
      )
  })

  it('字段配置实时保存，批量调整可取消或确定，重进页面恢复', async () => {
    const { wrapper } = mountPage(fakeApi(), 'columns-test')
    const click = async (selector: string) => {
      const node = document.querySelector<HTMLElement>(selector)
      expect(node, selector).toBeTruthy()
      node!.click()
      await settle()
    }
    await settle()
    await click('.sf-column-picker__trigger')
    await click('.field-picker [data-column="name"] .pin')
    await click('.field-picker [data-column="code"] .visibility')
    const storage = ['table-columns', 'test', 'columns-test', schema.listCode, 'builtin'].join(':')
    const read = () =>
      JSON.parse(localStorage.getItem(storage)!).columns.map((c: { key: string }) => c.key)
    expect(read()).not.toContain('code')
    expect(JSON.parse(localStorage.getItem(storage)!).columns).toContainEqual(
      expect.objectContaining({ key: 'name', fixed: 'left' }),
    )
    await click('.batch-fields')
    await click('.sf-batch-fields [data-option="code"]')
    await click('.sf-batch-fields .el-dialog__footer button')
    expect(read()).not.toContain('code')
    await click('.sf-column-picker__trigger')
    await click('.batch-fields')
    await click('.sf-batch-fields [data-option="code"]')
    await click('.sf-batch-fields [data-confirm-fields]')
    expect(read()).toContain('code')
    wrapper.unmount()
    const restored = mountPage(fakeApi(), 'columns-test').wrapper
    await settle()
    await click('.sf-column-picker__trigger')
    expect(
      document.querySelector('.field-picker [data-column="name"] .pin.el-button--primary'),
    ).toBeTruthy()
    restored.unmount()
    localStorage.removeItem(storage)
  })

  it('从三点菜单编辑全部，字段权限约束可选列，确定后保存并在重新进入时应用', async () => {
    const { wrapper, api } = mountPage()
    await settle()
    const click = async (selector: string) => {
      const element = document.querySelector<HTMLElement>(selector)
      expect(element, selector).toBeTruthy()
      element!.click()
      await settle()
    }
    await click('.view-tab .view-menu')
    const actions = document.querySelectorAll('.view-actions .el-dropdown-menu__item')
    expect(Array.from(actions, (item) => item.textContent?.trim())).toEqual([
      t('common.action.edit'),
      t('ui.kernel.schema_table.view.copy'),
      t('common.action.delete'),
    ])
    await click('.view-actions .el-dropdown-menu__item')
    await click('[data-section="permissions"]')
    await click('[data-permission="name"] .el-switch')
    await click('[data-section="columns"]')
    expect(document.querySelector('[data-option="name"]')).toBeNull()
    expect(document.querySelector('[data-chosen="name"]')).toBeNull()
    await click('.sf-view-editor .pane header .el-checkbox')
    expect(document.querySelectorAll('[data-chosen]').length).toBe(schema.fields.length - 1)
    await click('.sf-view-editor .pane header .el-checkbox')
    expect(document.querySelectorAll('[data-chosen]').length).toBe(0)
    await click('[data-option="spec"]')
    expect(document.querySelector('[data-chosen="spec"]')).not.toBeNull()
    await click('[data-section="filter"]')
    await click('.sf-view-editor .sf-filter-panel__add')
    const input = document.querySelector<HTMLInputElement>(
      '.sf-view-editor [data-filter] .el-input input',
    )!
    input.value = 'M'
    input.dispatchEvent(new Event('input', { bubbles: true }))
    await settle()
    await click('[data-section="sort"]')
    await click('.sf-view-editor section > .el-button')
    await click('[data-action="save-view"]')
    expect(api.kernel.createListView).toHaveBeenCalledTimes(1)
    const saved = await api.kernel.createListView.mock.results[0]!.value
    expect(saved.settings).toMatchObject({ groupField: 'materialType', isDefault: true })
    expect(saved.settings.allowedFields).not.toContain('name')
    expect(saved.columns.map((c: { key: string }) => c.key)).not.toContain('code')
    expect(saved.filters).toEqual([{ field: 'code', operator: 'contains', value: 'M' }])
    expect(saved.sort.length).toBe(2)
    wrapper.unmount()
    api.kernel.listListViews.mockResolvedValue([
      { ...saved, settings: { ...saved.settings, groupField: 'status' } },
    ])
    const restored = mountPage(api)
    await settle()
    expect(restored.wrapper.findAll('.material-types button')).toHaveLength(4)
    expect(restored.wrapper.find('.view-tab.is-current').exists()).toBe(true)
    expect(restored.wrapper.get('.sf-table__viewport').text()).not.toContain(
      t('field.basedata.material.name'),
    )
    expect(api.basedata.queryMaterials).toHaveBeenCalledWith(
      expect.objectContaining({ filters: saved.filters, sort: saved.sort }),
    )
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

  it('多选修改同一字段，保留每条物料的其他值和版本，重试跳过已保存的行', async () => {
    const api = fakeApi()
    const items = ['one', 'two'].map((id, index) => ({
      ...firstRow,
      id,
      version: index + 1,
      values: { code: id, name: id, spec: 'old' },
    }))
    api.basedata.queryMaterials.mockResolvedValue({ ...response, items })
    api.kernel.getFormSchema.mockResolvedValue({
      ...formSample,
      fields: formSample.fields
        .filter((field) => ['code', 'spec', 'images', 'status', 'name'].includes(field.key))
        .reverse(),
    })
    api.basedata.getMaterial.mockImplementation(async (id: string) =>
      items.find((item) => item.id === id),
    )
    api.basedata.updateMaterial
      .mockResolvedValueOnce({})
      .mockRejectedValueOnce(new TypeError('Failed to fetch'))
      .mockResolvedValueOnce({})
    const { wrapper } = mountPage(api)
    await settle()
    for (const check of wrapper.findAll('.vxe-table--main-wrapper .sf-seq input'))
      await check.setValue(true)
    await settle()
    clickButton(t('ui.basedata.material.batch.edit'), wrapper.get('.sf-table__batch').element)
    await settle()
    const dialog = wrapper.get('.material-batch')
    expect(dialog.text()).toContain(t('ui.basedata.material.batch.title'))
    expect(dialog.get('button.el-button--primary').attributes('disabled')).toBeDefined()
    await dialog.get('[data-field="spec"] input').setValue('new')
    clickButton(t('ui.basedata.material.batch.confirm'), dialog.element)
    await settle()
    expect(dialog.text()).toContain(t('ui.basedata.material.batch.progress', { done: 1, count: 2 }))
    clickButton(t('ui.basedata.material.batch.confirm'), dialog.element)
    await settle()
    expect(api.basedata.updateMaterial.mock.calls.map(([id]) => id)).toEqual(['one', 'two', 'two'])
    for (const item of items) {
      expect(api.basedata.updateMaterial).toHaveBeenCalledWith(
        item.id,
        expect.objectContaining({ version: item.version, values: { ...item.values, spec: 'new' } }),
      )
    }
  })

  it('多选只导出和删除勾选的物料，确认前不执行删除', async () => {
    const api = fakeApi()
    const items = ['one', 'two', 'three'].map((id) => ({
      ...firstRow,
      id,
      values: { ...firstRow.values, code: id },
    }))
    api.basedata.queryMaterials.mockResolvedValue({ ...response, items })
    const { wrapper } = mountPage(api)
    await settle()
    const checks = wrapper.findAll('.vxe-table--main-wrapper .sf-seq input')
    await checks[0]!.setValue(true)
    await checks[1]!.setValue(true)
    await settle()
    const toolbar = wrapper.get('.sf-table__batch').element
    expect(toolbar.textContent).toContain(t('ui.basedata.material.batch.selected', { count: 2 }))
    const url = vi.fn<(data: Blob) => string>(() => 'blob:test')
    URL.createObjectURL = url
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {})
    clickButton(t('common.action.export'), toolbar)
    expect(api.basedata.exportMaterials).not.toHaveBeenCalled()
    const csv = await url.mock.calls[0]![0].text()
    expect(csv).toContain('"one"')
    expect(csv).toContain('"two"')
    expect(csv).not.toContain('"three"')
    clickButton(t('common.action.delete'), toolbar)
    await settle()
    expect(api.basedata.deleteMaterial).not.toHaveBeenCalled()
    clickButton(t('common.action.delete'), document.querySelector('.el-message-box')!)
    await settle()
    expect(api.basedata.deleteMaterial.mock.calls).toEqual([['one'], ['two']])
    expect(wrapper.find('.sf-table__batch').exists()).toBe(false)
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
    t('ui.basedata.material.create'),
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
    expect(buttonTexts()).toContain(t('ui.basedata.material.create'))
    expect(buttonTexts()).toContain(t('common.action.edit'))
    expect(buttonTexts()).not.toContain(t('common.action.delete'))
    expect(buttonTexts()).not.toContain(t('ui.kernel.audit.record_title'))
  })

  it('勾选后切换为批量操作，撤销后恢复普通工具栏', async () => {
    mountWith([], true)
    await settle()
    const toolbar = () => document.querySelector('.sf-table__toolbar')!
    expect(toolbar().querySelector('.print-button')).toBeNull()
    document.querySelector<HTMLInputElement>('.sf-seq input')!.click()
    await settle()
    expect(toolbar().textContent).toContain(t('ui.basedata.material.batch.selected', { count: 1 }))
    expect(
      [...toolbar().querySelectorAll('button')].map((button) => button.textContent?.trim()),
    ).toEqual([
      t('common.action.export'),
      t('ui.kernel.print.entry'),
      t('ui.basedata.material.batch.edit'),
      t('common.action.delete'),
      t('ui.basedata.material.batch.cancel'),
    ])
    clickButton(t('ui.basedata.material.batch.cancel'), toolbar())
    await settle()
    expect(toolbar().textContent).toContain(t('ui.basedata.material.create'))
    expect(document.querySelector('.sf-seq.is-checked')).toBeNull()
  })

  it('没有查看权限：不显示打印入口（FE-306）', async () => {
    mountWith(['basedata.material.create'])
    await settle()
    document.querySelector<HTMLInputElement>('.sf-seq input')!.click()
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
