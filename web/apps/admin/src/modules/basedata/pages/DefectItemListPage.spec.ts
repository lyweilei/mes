import listSample from '@contracts/material.list.json'
import responseSample from '@contracts/material.query-response.json'
import { createAppI18n, type ListQueryResponse, type ListSchema } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia } from 'pinia'
import { afterEach, describe, expect, it, vi } from 'vitest'
import * as VxeTable from 'vxe-table'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import DefectItemListPage from './DefectItemListPage.vue'
import ProcessListPage from './ProcessListPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t
const schema = listSample as unknown as ListSchema
const response = responseSample as unknown as ListQueryResponse
const firstRow = response.items[0]!

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 100))
  await flushPromises()
}

function fakeApi() {
  return {
    kernel: {
      getListSchema: vi.fn(() => Promise.resolve(schema)),
      getFormSchema: vi.fn(),
      listListViews: vi.fn(() => Promise.resolve([])),
    },
    basedata: {
      queryDefectItems: vi.fn(() => Promise.resolve(response)),
      deleteDefectItem: vi.fn(() => Promise.resolve()),
      queryProcesses: vi.fn(() => Promise.resolve(response)),
      deleteProcess: vi.fn(() => Promise.resolve()),
    },
  }
}

function mountPage(page: typeof DefectItemListPage, api = fakeApi()) {
  const wrapper = mount(page, {
    global: {
      plugins: [ElementPlus, VxeTable, i18n, createPinia()],
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  return { wrapper, api }
}

function clickButton(text: string, root: ParentNode = document.body) {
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

describe('DefectItemListPage', () => {
  it('取不良品项列表 Schema，表格经不良品项查询接口取数', async () => {
    const { wrapper, api } = mountPage(DefectItemListPage)
    await settle()
    expect(api.kernel.getListSchema).toHaveBeenCalledWith('basedata.defect_item')
    expect(api.basedata.queryDefectItems).toHaveBeenCalledTimes(1)
    expect(wrapper.text()).toContain(String(firstRow.values.code))
  })

  it('删除：确认后调用删除接口并刷新列表', async () => {
    const { api } = mountPage(DefectItemListPage)
    await settle()
    clickButton(t('common.action.delete'))
    await settle()
    clickButton(t('common.action.delete'), document.body.querySelector('.el-message-box')!)
    await settle()
    expect(api.basedata.deleteDefectItem).toHaveBeenCalledWith(firstRow.id)
    expect(api.basedata.queryDefectItems).toHaveBeenCalledTimes(2)
  })
})

describe('ProcessListPage', () => {
  it('取工序列表 Schema，表格经工序查询接口取数', async () => {
    const { api } = mountPage(ProcessListPage as unknown as typeof DefectItemListPage)
    await settle()
    expect(api.kernel.getListSchema).toHaveBeenCalledWith('basedata.process')
    expect(api.basedata.queryProcesses).toHaveBeenCalledTimes(1)
  })

  it('删除：确认后调用工序删除接口', async () => {
    const { api } = mountPage(ProcessListPage as unknown as typeof DefectItemListPage)
    await settle()
    clickButton(t('common.action.delete'))
    await settle()
    clickButton(t('common.action.delete'), document.body.querySelector('.el-message-box')!)
    await settle()
    expect(api.basedata.deleteProcess).toHaveBeenCalledWith(firstRow.id)
  })
})
