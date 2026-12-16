import type { FilterCondition, ListQueryRequest } from '@mes/shared'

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

/** 版本列表每页条数；同一路线的版本数远小于它，一页取完 */
export const ROUTING_VERSIONS_PAGE_SIZE = 100

/** 工艺路线列表接到 Schema 表格的查询接口（契约 §7.4）；工艺路线暂不开放导出 */
export function routingListSource(api: ApiClients): { query: ListQueryFn } {
  return { query: (request: ListQueryRequest) => api.basedata.queryRoutings(request) }
}

/**
 * 版本列表的查询条件：同一路线的各版本由「新建版本」复制而来、名称相同，
 * 接口没有单独开放版本链，所以按名称精确匹配并按版本号倒序（后端 BE-210 未暴露 lineageId）。
 */
export function routingVersionsRequest(name: string): ListQueryRequest {
  const filters: FilterCondition[] = [{ field: 'name', operator: 'eq', value: name }]
  return {
    filters,
    sort: [{ field: 'versionNo', direction: 'desc' }],
    page: 1,
    pageSize: ROUTING_VERSIONS_PAGE_SIZE,
  }
}
