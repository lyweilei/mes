import type { AuditLogDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import AuditLogPage from './AuditLogPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const log: AuditLogDto = {
  id: 'l1',
  occurredAt: '2026-12-11T08:00:00Z',
  userId: 'u1',
  category: 'auth',
  action: 'login',
  objectCode: null,
  recordId: null,
  recordLabel: null,
  changes: [],
  detail: '设备 d1',
}

function setup() {
  const api = {
    kernel: {
      searchAuditLogs: vi.fn(() =>
        Promise.resolve({ items: [log], total: 1, page: 1, pageSize: 20 }),
      ),
      listBusinessObjects: vi.fn(() => Promise.resolve([{ code: 'basedata.material' }])),
      listFields: vi.fn(() => Promise.resolve([])),
    },
    basedata: {
      getUserNames: vi.fn(() => Promise.resolve({ items: [{ id: 'u1', name: '张三' }] })),
      queryUsers: vi.fn(() => Promise.resolve({ items: [], total: 0, page: 1, pageSize: 20 })),
    },
  }
  const wrapper = mount(AuditLogPage, {
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  return { api, wrapper }
}

describe('AuditLogPage', () => {
  it('首次加载第一页，显示操作人姓名、分类与动作', async () => {
    const { api, wrapper } = setup()
    await flushPromises()

    expect(api.kernel.searchAuditLogs).toHaveBeenCalledWith(
      undefined,
      undefined,
      undefined,
      undefined,
      undefined,
      undefined,
      undefined,
      1,
      20,
    )
    const text = wrapper.text()
    expect(text).toContain('张三')
    expect(text).toContain(t('enum.kernel.audit_category.auth'))
    expect(text).toContain(t('enum.kernel.audit_action.login'))
  })

  it('关键字查询回到第一页并带上条件；重置清空条件', async () => {
    const { api, wrapper } = setup()
    await flushPromises()
    await wrapper.find('.audit-page__keyword input').setValue(' 物料 ')
    const buttons = wrapper.findAll('button')
    await buttons.find((b) => b.text() === t('common.action.search'))?.trigger('click')
    await flushPromises()

    const call = api.kernel.searchAuditLogs.mock.calls.at(-1) as unknown as unknown[]
    expect(call[6]).toBe('物料')
    expect(call[7]).toBe(1)

    await buttons.find((b) => b.text() === t('common.action.reset'))?.trigger('click')
    await flushPromises()
    expect(
      (api.kernel.searchAuditLogs.mock.calls.at(-1) as unknown as unknown[])[6],
    ).toBeUndefined()
  })

  it('加载失败显示重试', async () => {
    const { api, wrapper } = setup()
    await flushPromises()
    api.kernel.searchAuditLogs.mockRejectedValueOnce(new TypeError('network'))
    await wrapper
      .findAll('button')
      .find((b) => b.text() === t('common.action.search'))
      ?.trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain(t('ui.kernel.audit.load_failed'))
  })
})
