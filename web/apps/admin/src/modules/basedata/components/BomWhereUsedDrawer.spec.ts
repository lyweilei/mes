import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import BomWhereUsedDrawer from './BomWhereUsedDrawer.vue'

const i18n = createAppI18n()

afterEach(() => {
  document.body.innerHTML = ''
})

describe('BomWhereUsedDrawer', () => {
  it('关闭未返回的请求后，以无物料重新打开，旧结果不会出现', async () => {
    let release: (value: unknown) => void = () => {}
    const api = {
      basedata: {
        getBomWhereUsed: vi.fn(() => new Promise((resolve) => (release = resolve))),
        lookupMaterials: vi.fn(() =>
          Promise.resolve({ items: [], total: 0, page: 1, pageSize: 20 }),
        ),
      },
    }
    const wrapper = mount(BomWhereUsedDrawer, {
      props: { open: true, materialId: 'm1', materialLabel: 'P-1' },
      global: {
        plugins: [ElementPlus, i18n],
        provide: { [API_CLIENTS]: api as unknown as ApiClients },
      },
      attachTo: document.body,
    })
    await flushPromises()
    expect(api.basedata.getBomWhereUsed).toHaveBeenCalledTimes(1)

    await wrapper.setProps({ open: false })
    await wrapper.setProps({ open: true, materialId: null, materialLabel: '' })
    await flushPromises()
    release({
      materialId: 'm1',
      items: [
        {
          level: 1,
          bomId: 'x',
          bomCode: 'STALE-BOM',
          versionNo: 'V1',
          status: 'active',
          parentMaterialId: 'p',
          parentMaterialCode: 'P',
          parentMaterialName: 'n',
          lineNo: 1,
        },
      ],
      total: 1,
      page: 1,
      pageSize: 20,
    })
    await flushPromises()
    expect(document.body.textContent).not.toContain('STALE-BOM')
  })
})
