import {
  createAppI18n,
  type ListQueryRequest,
  type ListQueryResponse,
  type ListSchema,
  type RecordData,
} from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia } from 'pinia'
import { afterEach, describe, expect, it, vi, type Mock } from 'vitest'
import * as VxeTable from 'vxe-table'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import RecordTreePage from './RecordTreePage.vue'
import type { RecordPageConfig } from './types'

const i18n = createAppI18n()

const field = (key: string) => ({ key, type: 'text', label: key, filterable: true })
const schema = {
  schemaVersion: '1',
  objectCode: 'sample.category',
  listCode: 'default',
  revision: 'r1',
  fields: [field('name'), field('code')],
  columns: [{ key: 'name' }, { key: 'code' }],
  pageSizes: [20],
  defaultPageSize: 20,
  export: { enabled: false, syncMaxRows: 0 },
} as unknown as ListSchema

const row = (id: string, name: string, parentId: string | null = null): RecordData => ({
  id,
  version: 1,
  values: { code: `C${id}`, name, parentId },
})

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 50))
  await flushPromises()
}

afterEach(() => {
  document.body.innerHTML = ''
})

type Query = (request: ListQueryRequest) => Promise<ListQueryResponse>

function mountPage(query: Mock<Query>, remove = vi.fn(() => Promise.resolve())) {
  const api = { kernel: { getListSchema: vi.fn(() => Promise.resolve(schema)) } }
  const config: RecordPageConfig = {
    objectCode: 'sample.category',
    permission: 'sample.category',
    labelField: 'name',
    tree: { parentField: 'parentId', columns: ['name', 'code'] },
    source: () => ({ query, get: vi.fn(), create: vi.fn(), update: vi.fn(), remove }),
  }
  return mount(RecordTreePage, {
    props: { config },
    global: {
      plugins: [ElementPlus, VxeTable, i18n, createPinia()],
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
}

describe('RecordTreePage（树形记录页）', () => {
  it('分页取全部记录并按上级组树', async () => {
    const pages: Record<number, ListQueryResponse> = {
      1: { items: [row('1', '原材料'), row('2', '钢材', '1')], total: 3, page: 1, pageSize: 200 },
      2: { items: [row('3', '圆钢', '2')], total: 3, page: 2, pageSize: 200 },
    }
    const query = vi.fn<Query>((request) => Promise.resolve(pages[request.page ?? 1]!))

    mountPage(query)
    await settle()

    expect(query).toHaveBeenCalledTimes(2)
    expect(query).toHaveBeenNthCalledWith(1, { page: 1, pageSize: 200 })
    expect(query).toHaveBeenNthCalledWith(2, { page: 2, pageSize: 200 })
    // 原材料 → 钢材 → 圆钢 三层嵌套，有下级的两个节点带展开图标
    expect(document.body.textContent).toContain('圆钢')
    expect(document.body.querySelectorAll('.el-table__expand-icon')).toHaveLength(2)
  })

  it('搜索命中下级时展开其上级路径', async () => {
    const query = vi.fn<Query>(() =>
      Promise.resolve({
        items: [row('1', '原材料'), row('2', '钢材', '1'), row('3', '圆钢', '2'), row('4', '成品')],
        total: 4,
        page: 1,
        pageSize: 200,
      }),
    )
    const wrapper = mountPage(query)
    await settle()

    await wrapper.find('input').setValue('圆钢')
    await settle()

    expect(document.body.textContent).toContain('原材料')
    expect(document.body.textContent).toContain('钢材')
    expect(document.body.textContent).toContain('圆钢')
    expect(document.body.textContent).not.toContain('成品')
  })

  it('删除：确认后调用删除接口并重新取数', async () => {
    const query = vi.fn<Query>(() =>
      Promise.resolve({ items: [row('1', '原材料')], total: 1, page: 1, pageSize: 200 }),
    )
    const remove = vi.fn(() => Promise.resolve())
    mountPage(query, remove)
    await settle()

    const click = (text: string, root: ParentNode = document.body) =>
      [...root.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)?.click()
    click(i18n.global.t('common.action.delete'))
    await settle()
    click(i18n.global.t('common.action.delete'), document.body.querySelector('.el-message-box')!)
    await settle()

    expect(remove).toHaveBeenCalledWith('1')
    expect(query).toHaveBeenCalledTimes(2)
  })
})
