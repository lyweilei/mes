import type { ApiClients } from '@/platform/api/api-clients'
import { describe, expect, it, vi } from 'vitest'

import {
  defectItemPage,
  departmentPage,
  equipmentPage,
  equipmentTypePage,
  materialCategoryPage,
  processPage,
  unitPage,
  userPage,
} from './record-pages'

/** 每个配置必须把通用记录页的 get / create / update / remove / query 对到各自的生成客户端方法 */
const cases = [
  { page: equipmentPage, object: 'basedata.equipment', name: 'Equipment', plural: 'Equipments' },
  {
    page: equipmentTypePage,
    object: 'basedata.equipment_type',
    name: 'EquipmentType',
    plural: 'EquipmentTypes',
  },
  {
    page: defectItemPage,
    object: 'basedata.defect_item',
    name: 'DefectItem',
    plural: 'DefectItems',
  },
  { page: processPage, object: 'basedata.process', name: 'Process', plural: 'Processes' },
  {
    page: materialCategoryPage,
    object: 'basedata.material_category',
    name: 'MaterialCategory',
    plural: 'MaterialCategories',
  },
  {
    page: departmentPage,
    object: 'basedata.department',
    name: 'Department',
    plural: 'Departments',
  },
  { page: unitPage, object: 'basedata.unit', name: 'Unit', plural: 'Units' },
] as const

describe('basedata.user 记录页配置', () => {
  it('用户不可删除，其余接口映射到生成客户端方法', async () => {
    const calls: Record<string, ReturnType<typeof vi.fn>> = {}
    const basedata = new Proxy(
      {},
      { get: (_target, key: string) => (calls[key] ??= vi.fn(() => Promise.resolve({}))) },
    )
    const source = userPage.source({ basedata } as unknown as ApiClients)
    const request = { values: {} }

    await source.query({})
    await source.get('1')
    await source.create(request)
    await source.update('1', request)

    expect(source.remove).toBeUndefined()
    expect(calls.queryUsers).toHaveBeenCalledWith({})
    expect(calls.getUser).toHaveBeenCalledWith('1')
    expect(calls.createUser).toHaveBeenCalledWith(request)
    expect(calls.updateUser).toHaveBeenCalledWith('1', request)
  })
})

describe.each(cases)('$object 记录页配置', ({ page, object, name, plural }) => {
  it('权限前缀与对象代码一致', () => {
    expect(page.objectCode).toBe(object)
    expect(page.permission).toBe(object)
  })

  it('接口映射到对应的生成客户端方法', async () => {
    const calls: Record<string, ReturnType<typeof vi.fn>> = {}
    const basedata = new Proxy(
      {},
      {
        get: (_target, key: string) => (calls[key] ??= vi.fn(() => Promise.resolve({}))),
      },
    )
    const source = page.source({ basedata } as unknown as ApiClients)
    const request = { values: {} }

    await source.query({})
    await source.get('1')
    await source.create(request)
    await source.update('1', request)
    await source.remove?.('1')

    expect(calls[`query${plural}`]).toHaveBeenCalledWith({})
    expect(calls[`get${name}`]).toHaveBeenCalledWith('1')
    expect(calls[`create${name}`]).toHaveBeenCalledWith(request)
    expect(calls[`update${name}`]).toHaveBeenCalledWith('1', request)
    expect(calls[`delete${name}`]).toHaveBeenCalledWith('1')
  })
})
