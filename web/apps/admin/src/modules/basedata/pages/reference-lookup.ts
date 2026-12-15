import type { ApiClients } from '@/platform/api/api-clients'
import type { LookupResult, ReferenceLookup } from '@/platform/schema-table/types'

const EMPTY: LookupResult = { items: [], total: 0, page: 1, pageSize: 20 }

/**
 * 引用候选查询：表单 Schema 给出的 lookupUrl 对应到生成的客户端方法（07 规范 §5：不直接发请求）。
 * 不认识的地址返回空候选，避免整个表单因一个未接入的引用列而报错。
 */
export function referenceLookup(api: ApiClients): ReferenceLookup {
  return async (lookupUrl, params) => {
    const extra = params.extra ?? {}
    const materialType = typeof extra.materialType === 'string' ? extra.materialType : undefined
    switch (lookupUrl) {
      case '/api/basedata/materials/lookup':
        return api.basedata.lookupMaterials(
          params.keyword,
          materialType,
          params.page,
          params.pageSize,
        )
      case '/api/basedata/units/lookup':
        return api.basedata.lookupUnits(params.keyword, params.page, params.pageSize)
      case '/api/basedata/material-categories/lookup':
        return api.basedata.lookupMaterialCategories(params.keyword, params.page, params.pageSize)
      case '/api/basedata/defect-items/lookup':
        return api.basedata.lookupDefectItems(params.keyword, params.page, params.pageSize)
      case '/api/basedata/processes/lookup':
        return api.basedata.lookupProcesses(params.keyword, params.page, params.pageSize)
      case '/api/basedata/processes/report-user-lookup':
        return api.basedata.lookupProcessReportUsers(params.keyword, params.page, params.pageSize)
      default:
        return EMPTY
    }
  }
}
