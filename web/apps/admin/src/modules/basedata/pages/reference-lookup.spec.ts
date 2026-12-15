import { describe, expect, it, vi } from 'vitest'

import type { ApiClients } from '@/platform/api/api-clients'

import { referenceLookup } from './reference-lookup'

const result = { items: [{ id: 'x', label: 'X' }], total: 1, page: 1, pageSize: 20 }

function fakeApi() {
  const fn = () => vi.fn(() => Promise.resolve(result))
  return {
    basedata: {
      lookupMaterials: fn(),
      lookupUnits: fn(),
      lookupMaterialCategories: fn(),
      lookupDefectItems: fn(),
      lookupProcesses: fn(),
      lookupProcessReportUsers: fn(),
    },
  }
}

describe('referenceLookup', () => {
  const params = { keyword: 'k', page: 2, pageSize: 10 }

  it.each([
    ['/api/basedata/units/lookup', 'lookupUnits'],
    ['/api/basedata/material-categories/lookup', 'lookupMaterialCategories'],
    ['/api/basedata/defect-items/lookup', 'lookupDefectItems'],
    ['/api/basedata/processes/lookup', 'lookupProcesses'],
    ['/api/basedata/processes/report-user-lookup', 'lookupProcessReportUsers'],
  ] as const)('%s 分发到 %s', async (url, method) => {
    const api = fakeApi()
    const out = await referenceLookup(api as unknown as ApiClients)(url, params)
    expect(out).toBe(result)
    expect(api.basedata[method]).toHaveBeenCalledWith('k', 2, 10)
  })

  it('物料候选带上物料类型', async () => {
    const api = fakeApi()
    await referenceLookup(api as unknown as ApiClients)('/api/basedata/materials/lookup', {
      ...params,
      extra: { materialType: 'raw' },
    })
    expect(api.basedata.lookupMaterials).toHaveBeenCalledWith('k', 'raw', 2, 10)
  })

  it('不认识的地址返回空候选，不报错', async () => {
    const out = await referenceLookup(fakeApi() as unknown as ApiClients)('/api/other', params)
    expect(out.items).toEqual([])
  })
})
