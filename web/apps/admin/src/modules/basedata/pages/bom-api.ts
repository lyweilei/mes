import type { ListQueryRequest } from '@mes/shared'

import type { ApiClients } from '@/platform/api/api-clients'
import type { ListQueryFn } from '@/platform/schema-table/types'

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

export { referenceLookup } from './reference-lookup'
