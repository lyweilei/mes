import listSample from '@contracts/material.list.json'
import responseSample from '@contracts/material.query-response.json'
import { createAppI18n, type ListQueryResponse, type ListSchema } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia } from 'pinia'
import { afterEach, describe, expect, it, vi } from 'vitest'
import * as VxeTable from 'vxe-table'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import RecordListPage from './RecordListPage.vue'
import type { RecordPageConfig } from './types'

const i18n = createAppI18n()
const schema = listSample as unknown as ListSchema
const response = responseSample as unknown as ListQueryResponse

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 100))
  await flushPromises()
}

afterEach(() => {
  document.body.innerHTML = ''
})

describe('RecordListPage（配置驱动的记录页）', () => {
  it('按配置取 Schema 与数据，不需要模块手写页面', async () => {
    const query = vi.fn(() => Promise.resolve(response))
    const api = {
      kernel: {
        getListSchema: vi.fn(() => Promise.resolve(schema)),
        listListViews: vi.fn(() => Promise.resolve([])),
      },
    }
    const config: RecordPageConfig = {
      objectCode: 'sample.voucher',
      permission: 'sample.voucher',
      source: () => ({
        query,
        get: vi.fn(),
        create: vi.fn(),
        update: vi.fn(),
        remove: vi.fn(),
      }),
    }

    mount(RecordListPage, {
      props: { config },
      global: {
        plugins: [ElementPlus, VxeTable, i18n, createPinia()],
        provide: { [API_CLIENTS]: api as unknown as ApiClients },
      },
      attachTo: document.body,
    })
    await settle()

    expect(api.kernel.getListSchema).toHaveBeenCalledWith('sample.voucher')
    expect(query).toHaveBeenCalled()
    expect(document.body.textContent).toContain('样例单据')
  })
})
