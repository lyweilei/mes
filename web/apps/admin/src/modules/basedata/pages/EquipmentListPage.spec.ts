import listSample from '@contracts/material.list.json'
import responseSample from '@contracts/material.query-response.json'
import { createAppI18n, type ListQueryResponse, type ListSchema } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia } from 'pinia'
import { afterEach, describe, expect, it, vi } from 'vitest'
import * as VxeTable from 'vxe-table'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import EquipmentListPage from './EquipmentListPage.vue'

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
      queryEquipments: vi.fn(() => Promise.resolve(response)),
      deleteEquipment: vi.fn(() => Promise.resolve()),
    },
  }
}

function mountPage(page: typeof EquipmentListPage, api = fakeApi()) {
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

describe('EquipmentListPage', () => {
  it('取设备列表 Schema，表格经设备查询接口取数', async () => {
    const { wrapper, api } = mountPage(EquipmentListPage)
    await settle()
    expect(api.kernel.getListSchema).toHaveBeenCalledWith('basedata.equipment')
    expect(api.basedata.queryEquipments).toHaveBeenCalledTimes(1)
    expect(wrapper.text()).toContain(String(firstRow.values.code))
  })

  it('删除：确认后调用删除接口并刷新列表', async () => {
    const { api } = mountPage(EquipmentListPage)
    await settle()
    clickButton(t('common.action.delete'))
    await settle()
    clickButton(t('common.action.delete'), document.body.querySelector('.el-message-box')!)
    await settle()
    expect(api.basedata.deleteEquipment).toHaveBeenCalledWith(firstRow.id)
    expect(api.basedata.queryEquipments).toHaveBeenCalledTimes(2)
  })
})
