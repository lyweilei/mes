import type { ListQueryRequest } from '@mes/shared'

import type { ApiClients } from '@/platform/api/api-clients'
import type { ListQueryFn } from '@/platform/schema-table/types'

/** 工艺路线表头的业务对象代码（BE-210） */
export const ROUTING_OBJECT = 'basedata.routing'

/** 工艺路线状态（RoutingStatuses） */
export const ROUTING_STATUS = {
  draft: 'draft',
  inReview: 'in_review',
  active: 'active',
  inactive: 'inactive',
} as const

/** 工艺路线列表接到 Schema 表格的查询接口（契约 §7.4）；工艺路线暂不开放导出 */
export function routingListSource(api: ApiClients): { query: ListQueryFn } {
  return { query: (request: ListQueryRequest) => api.basedata.queryRoutings(request) }
}
