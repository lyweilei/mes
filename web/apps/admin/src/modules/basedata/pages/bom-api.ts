import type { ListQueryRequest } from '@mes/shared'

import type { ApiClients } from '@/platform/api/api-clients'
import type { ListQueryFn, LookupResult, ReferenceLookup } from '@/platform/schema-table/types'

/** BOM 的业务对象代码（BE-211） */
export const BOM_OBJECT = 'basedata.bom'

/** 后端循环引用错误码（规范 04 §5）：字段级错误的 args.path 是物料编码链 */
export const BOM_CIRCULAR_REFERENCE = 'basedata.bom.circular_reference'

/** BOM 状态（BomStatuses） */
export const BOM_STATUS = {
  draft: 'draft',
  inReview: 'in_review',
  active: 'active',
  inactive: 'inactive',
} as const

export const BOM_STATUS_LIST = Object.values(BOM_STATUS)

/** BOM 列表接到 Schema 表格的查询接口（契约 §7.4）；BOM 暂不开放导出 */
export function bomListSource(api: ApiClients): { query: ListQueryFn } {
  return { query: (request: ListQueryRequest) => api.basedata.queryBoms(request) }
}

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
      default:
        return EMPTY
    }
  }
}
