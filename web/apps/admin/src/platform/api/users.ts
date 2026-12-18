import type { FilterCondition, RecordData } from '@mes/shared'

import type { ApiClients } from './api-clients'

/** 选人下拉用的用户摘要：由用户记录（Schema 记录，ADR 0087）摊平而来 */
export interface UserOption {
  id: string
  account: string
  name: string
  isEnabled: boolean
}

const PAGE_SIZE = 200
const MAX_PAGES = 50

export function toUserOption(record: RecordData): UserOption {
  return {
    id: record.id,
    account: String(record.values.account ?? ''),
    name: String(record.values.name ?? ''),
    isEnabled: record.values.status === 'active',
  }
}

/** 按账号升序分页取用户（含停用），`maxItems` 缺省取全部；需要用户查看权限 */
export async function queryUserOptions(
  api: ApiClients,
  options: { keyword?: string; maxItems?: number } = {},
): Promise<UserOption[]> {
  const keyword = options.keyword?.trim()
  const filters: FilterCondition[] = keyword
    ? [{ field: 'name', operator: 'contains', value: keyword }]
    : []
  const all: UserOption[] = []
  const pageSize = Math.min(PAGE_SIZE, options.maxItems ?? PAGE_SIZE)
  for (let page = 1; page <= MAX_PAGES; page++) {
    const result = await api.basedata.queryUsers({
      filters,
      sort: [{ field: 'account', direction: 'asc' }],
      page,
      pageSize,
    })
    all.push(...result.items.map(toUserOption))
    if (
      all.length >= result.total ||
      (options.maxItems !== undefined && all.length >= options.maxItems)
    ) {
      break
    }
  }
  return all
}
