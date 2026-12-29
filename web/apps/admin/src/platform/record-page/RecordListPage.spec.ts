import listSample from '@contracts/material.list.json'
import responseSample from '@contracts/material.query-response.json'
import { createAppI18n, type ListQueryResponse, type ListSchema } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, describe, expect, it, vi } from 'vitest'
import * as VxeTable from 'vxe-table'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { usePermissionStore } from '@/platform/permission/permission.store'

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

function clickButton(text: string, root: ParentNode = document.body) {
  const button = [...root.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)
  if (!button) {
    throw new Error(`button ${text} not found`)
  }
  button.click()
}

describe('RecordListPage（配置驱动的记录页）', () => {
  it('删除：确认后调用配置的删除接口并刷新列表', async () => {
    const query = vi.fn(() => Promise.resolve(response))
    const remove = vi.fn(() => Promise.resolve())
    const api = {
      kernel: {
        getListSchema: vi.fn(() => Promise.resolve(schema)),
        listListViews: vi.fn(() => Promise.resolve([])),
      },
    }
    const config: RecordPageConfig = {
      objectCode: 'sample.voucher',
      permission: 'sample.voucher',
      source: () => ({ query, get: vi.fn(), create: vi.fn(), update: vi.fn(), remove }),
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

    clickButton(i18n.global.t('common.action.delete'))
    await settle()
    clickButton(
      i18n.global.t('common.action.delete'),
      document.body.querySelector('.el-message-box')!,
    )
    await settle()

    expect(remove).toHaveBeenCalledWith(response.items[0]!.id)
    expect(query).toHaveBeenCalledTimes(2)
  })

  it('状态流转：列表行不带版本号，先重读最新记录再带它的版本触发', async () => {
    const query = vi.fn(() => Promise.resolve(response))
    const get = vi.fn(() => Promise.resolve({ ...response.items[0]!, version: 9 }))
    const fire = vi.fn(() => Promise.resolve(response.items[0]!))
    const api = {
      kernel: {
        getListSchema: vi.fn(() => Promise.resolve(schema)),
        listListViews: vi.fn(() => Promise.resolve([])),
      },
    }
    const config: RecordPageConfig = {
      objectCode: 'sample.voucher',
      permission: 'sample.voucher',
      workflow: { statusField: 'status', handled: ['submit'] },
      source: () => ({
        query,
        get,
        create: vi.fn(),
        update: vi.fn(),
        loadActions: vi.fn(() =>
          Promise.resolve([{ action: 'submit', to: 'submitted', permissionCode: '' }]),
        ),
        fire,
      }),
    }
    const pinia = createPinia()
    setActivePinia(pinia)
    usePermissionStore().apply({ isAdmin: true, codes: [] })
    mount(RecordListPage, {
      props: { config },
      global: {
        plugins: [ElementPlus, VxeTable, i18n, pinia],
        provide: { [API_CLIENTS]: api as unknown as ApiClients },
      },
      attachTo: document.body,
    })
    await settle()

    clickButton(i18n.global.t('action.sample.voucher.submit'))
    await settle()

    expect(get).toHaveBeenCalledWith(response.items[0]!.id)
    expect(fire).toHaveBeenCalledWith(response.items[0]!.id, 'submit', 9)
  })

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
    const page = document.querySelector('.el-card[role="region"]')
    expect(page?.getAttribute('aria-label')).toBe('样例单据')
    expect(page?.querySelector('.el-card__header')).toBeNull()
  })
})
