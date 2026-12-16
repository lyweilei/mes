import formSample from '@contracts/bom.form.json'
import recordSample from '@contracts/bom.record.json'
import { createAppI18n, type FormSchema, type ListSchema, type RecordData } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, describe, expect, it, vi } from 'vitest'
import * as VxeTable from 'vxe-table'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import BomListPage from './BomListPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const listSchema: ListSchema = {
  schemaVersion: '1.1',
  objectCode: 'basedata.bom',
  listCode: 'basedata.bom.default',
  revision: 'r1',
  fields: [
    { key: 'code', type: 'text', source: 'system', labelKey: 'field.basedata.bom.code' },
    { key: 'status', type: 'text', source: 'system', labelKey: 'field.basedata.bom.status' },
  ],
  columns: [{ key: 'code' }, { key: 'status' }],
  defaultPageSize: 20,
  pageSizes: [20],
  export: { enabled: false },
} as unknown as ListSchema

function row(id: string, status: string): RecordData {
  return {
    id,
    version: 1,
    values: { code: `BOM-${id}`, status, parentMaterialId: 'm1' },
    display: { parentMaterialId: '电机总成' },
  } as unknown as RecordData
}

function fakeApi(rows: RecordData[]) {
  return {
    kernel: {
      getListSchema: vi.fn(() => Promise.resolve(listSchema)),
      getFormSchema: vi.fn(() => Promise.resolve(formSample as unknown as FormSchema)),
      listListViews: vi.fn(() => Promise.resolve([])),
    },
    basedata: {
      queryBoms: vi.fn(() =>
        Promise.resolve({ items: rows, total: rows.length, page: 1, pageSize: 20 }),
      ),
      getBom: vi.fn(() => Promise.resolve(recordSample as unknown as RecordData)),
      deleteBom: vi.fn(() => Promise.resolve()),
      getBomActionsByStatus: vi.fn((status: string) =>
        Promise.resolve(
          status === 'draft'
            ? [{ action: 'submit', to: 'in_review', permissionCode: 'basedata.bom.submit' }]
            : status === 'active'
              ? [
                  {
                    action: 'deactivate',
                    to: 'inactive',
                    permissionCode: 'basedata.bom.deactivate',
                  },
                ]
              : [],
        ),
      ),
      getBomActions: vi.fn((id: string) =>
        Promise.resolve(
          id.startsWith('d')
            ? [{ action: 'submit', to: 'in_review', permissionCode: 'basedata.bom.submit' }]
            : [{ action: 'deactivate', to: 'inactive', permissionCode: 'basedata.bom.deactivate' }],
        ),
      ),
      submitBom: vi.fn(() => Promise.resolve({ status: 'in_review' })),
      deactivateBom: vi.fn(() => Promise.resolve(row('x', 'inactive'))),
      createBomVersion: vi.fn(() => Promise.resolve(row('y', 'draft'))),
      expandBom: vi.fn(() =>
        Promise.resolve({
          bomId: 'd1',
          parentMaterialId: 'm1',
          parentMaterialCode: 'P-1',
          parentMaterialName: '电机总成',
          quantity: '1',
          levels: 10,
          nodes: [],
        }),
      ),
      getBomWhereUsed: vi.fn(() => Promise.resolve({ items: [], total: 0, page: 1, pageSize: 20 })),
      lookupMaterials: vi.fn(() => Promise.resolve({ items: [], total: 0, page: 1, pageSize: 20 })),
    },
  }
}

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 100))
  await flushPromises()
}

function mountPage(api: ReturnType<typeof fakeApi>, codes: string[] | 'admin' = 'admin') {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply(
    codes === 'admin' ? { isAdmin: true, codes: [] } : { isAdmin: false, codes },
  )
  const wrapper = mount(BomListPage, {
    global: {
      plugins: [ElementPlus, VxeTable, i18n, pinia],
      directives: { permission: vPermission },
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  return wrapper
}

/** 行操作按钮文本（按页面文本顺序）；只取可见的 */
function actionTexts(): string[] {
  return [...document.body.querySelectorAll<HTMLButtonElement>('button')]
    .filter((b) => b.style.display !== 'none')
    .map((b) => b.textContent?.trim() ?? '')
}

function click(text: string, root: ParentNode = document.body) {
  const button = [...root.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)
  if (!button) {
    throw new Error(`button ${text} not found`)
  }
  button.click()
}

afterEach(() => {
  document.body.innerHTML = ''
  vi.restoreAllMocks()
})

describe('BomListPage', () => {
  it('取 BOM 列表 Schema，表格经 BOM 查询接口取数', async () => {
    const api = fakeApi([row('d1', 'draft')])
    const wrapper = mountPage(api)
    await settle()
    expect(api.kernel.getListSchema).toHaveBeenCalledWith('basedata.bom')
    expect(api.basedata.queryBoms).toHaveBeenCalledTimes(1)
    expect(wrapper.text()).toContain('BOM-d1')
  })

  it('行操作按状态显示：草稿可编辑 / 提交 / 删除，已生效可失效 / 新建版本', async () => {
    mountPage(fakeApi([row('d1', 'draft'), row('a1', 'active')]))
    await settle()
    const texts = actionTexts()
    const count = (label: string) => texts.filter((x) => x === label).length
    expect(count(t('common.action.edit'))).toBe(1)
    expect(count(t('action.basedata.bom.submit'))).toBe(1)
    expect(count(t('common.action.delete'))).toBe(1)
    expect(count(t('action.basedata.bom.deactivate'))).toBe(1)
    expect(count(t('ui.basedata.bom.action.new_version'))).toBe(1)
    expect(count(t('ui.basedata.bom.action.expand'))).toBe(2)
  })

  it('同状态的多行只按状态取一次动作，不依赖具体记录', async () => {
    const api = fakeApi([row('d1', 'draft'), row('d2', 'draft'), row('a1', 'active')])
    mountPage(api)
    await settle()
    const calls = api.basedata.getBomActionsByStatus.mock.calls.map((call) => call[0]).sort()
    expect(calls).toEqual(['active', 'draft'])
    expect(api.basedata.getBomActions).not.toHaveBeenCalled()
  })

  it('没有写权限时隐藏新增与写操作，查看与展开仍可用', async () => {
    mountPage(fakeApi([row('d1', 'draft')]), ['basedata.bom.view'])
    await settle()
    const texts = actionTexts()
    expect(texts).not.toContain(t('common.action.create'))
    expect(texts).not.toContain(t('common.action.edit'))
    expect(texts).not.toContain(t('common.action.delete'))
    expect(texts).toContain(t('common.action.view'))
    expect(texts).toContain(t('ui.basedata.bom.action.expand'))
  })

  it('删除草稿：确认后调用删除接口并刷新', async () => {
    const api = fakeApi([row('d1', 'draft')])
    mountPage(api)
    await settle()
    click(t('common.action.delete'))
    await settle()
    const box = document.body.querySelector('.el-message-box')!
    expect(box.textContent).toContain(t('ui.basedata.bom.confirm.delete', { code: 'BOM-d1' }))
    click(t('common.action.confirm'), box)
    await settle()
    expect(api.basedata.deleteBom).toHaveBeenCalledWith('d1')
    expect(api.basedata.queryBoms).toHaveBeenCalledTimes(2)
  })

  it('提交审核：确认后调用提交接口', async () => {
    const api = fakeApi([row('d1', 'draft')])
    mountPage(api)
    await settle()
    click(t('action.basedata.bom.submit'))
    await settle()
    click(t('common.action.confirm'), document.body.querySelector('.el-message-box')!)
    await settle()
    expect(api.basedata.submitBom).toHaveBeenCalledWith('d1')
  })

  it('详情弹窗里显示状态动作，点击后关闭弹窗并走确认与提交', async () => {
    const api = fakeApi([row('d1', 'draft')])
    api.basedata.getBom.mockResolvedValue(row('d1', 'draft'))
    mountPage(api)
    await settle()
    click(t('common.action.view'))
    await settle()
    const dialog = document.body.querySelector('.el-dialog')!
    click(t('action.basedata.bom.submit'), dialog)
    await settle()
    click(t('common.action.confirm'), document.body.querySelector('.el-message-box')!)
    await settle()
    expect(api.basedata.submitBom).toHaveBeenCalledWith('d1')
  })

  it('失效、新建版本分别调用对应接口', async () => {
    const api = fakeApi([row('a1', 'active')])
    mountPage(api)
    await settle()
    click(t('action.basedata.bom.deactivate'))
    await settle()
    click(t('common.action.confirm'), document.body.querySelector('.el-message-box')!)
    await settle()
    expect(api.basedata.deactivateBom).toHaveBeenCalledWith('a1')
    document.body
      .querySelectorAll('.el-message-box__wrapper, .el-overlay')
      .forEach((e) => e.remove())

    click(t('ui.basedata.bom.action.new_version'))
    await settle()
    click(t('common.action.confirm'), document.body.querySelector('.el-message-box')!)
    await settle()
    expect(api.basedata.createBomVersion).toHaveBeenCalledWith('a1')
  })

  it('多级展开按 BOM 与默认层数、数量基数取数', async () => {
    const api = fakeApi([row('a1', 'active')])
    mountPage(api)
    await settle()
    click(t('ui.basedata.bom.action.expand'))
    await settle()
    expect(api.basedata.expandBom).toHaveBeenCalledWith('a1', 10, '1')
    expect(document.body.textContent).toContain('P-1')
  })

  it('反查以该 BOM 的父项物料取数', async () => {
    const api = fakeApi([row('a1', 'active')])
    mountPage(api)
    await settle()
    click(t('ui.basedata.bom.action.where_used_parent'))
    await settle()
    expect(api.basedata.getBomWhereUsed).toHaveBeenCalledWith('m1', 1, undefined, 1, 20)
  })

  it('查看：以 view 模式取表单 Schema 并读取记录', async () => {
    const api = fakeApi([row('a1', 'active')])
    mountPage(api)
    await settle()
    click(t('common.action.view'))
    await settle()
    expect(api.kernel.getFormSchema).toHaveBeenCalledWith('basedata.bom', 'view')
    expect(api.basedata.getBom).toHaveBeenCalledWith('a1')
  })

  it('Schema 加载失败时显示重试', async () => {
    const api = fakeApi([])
    api.kernel.getListSchema.mockRejectedValueOnce(new TypeError('Failed to fetch'))
    const wrapper = mountPage(api)
    await settle()
    expect(wrapper.text()).toContain(t('ui.basedata.bom.schema_failed'))
    await wrapper.find('.el-result button').trigger('click')
    await settle()
    expect(api.kernel.getListSchema).toHaveBeenCalledTimes(2)
  })
})
