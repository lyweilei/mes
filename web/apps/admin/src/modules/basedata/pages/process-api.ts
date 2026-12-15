import type { ExportRequest, JsonValue, ListQueryRequest } from '@mes/shared'

import type { ApiClients } from '@/platform/api/api-clients'
import { saveFile } from '@/platform/api/download'
import type { ExportFn, ListQueryFn, LookupResult } from '@/platform/schema-table/types'

/** 工序的业务对象代码（BE-209） */
export const PROCESS_OBJECT = 'basedata.process'

/** 工序的两个明细子表（ADR 0062 #2）：子表键与行里唯一的引用列 */
export const REPORT_USERS = { key: 'reportUsers', column: 'userId' } as const
export const DEFECT_ITEMS = { key: 'defectItems', column: 'defectItemId' } as const

export type DetailKind = typeof REPORT_USERS | typeof DEFECT_ITEMS

type Row = Record<string, JsonValue>

const EXPORT_FALLBACK_NAME = 'processes.xlsx'

/** 工序列表接到 Schema 表格的数据接口（契约 §7.4、§7.5） */
export function processListSource(api: ApiClients): { query: ListQueryFn; exportData: ExportFn } {
  return {
    query: (request: ListQueryRequest) => api.basedata.queryProcesses(request),
    exportData: async (request: ExportRequest) => {
      saveFile(await api.basedata.exportProcesses(request), EXPORT_FALLBACK_NAME)
    },
  }
}

/** 报工用户 / 不良品项的候选查询（只含启用项） */
export type PickLookup = (keyword: string) => Promise<LookupResult>

export function reportUserLookup(api: ApiClients): PickLookup {
  return (keyword) => api.basedata.lookupProcessReportUsers(keyword, 1, 20)
}

export function defectItemLookup(api: ApiClients): PickLookup {
  return (keyword) => api.basedata.lookupDefectItems(keyword, 1, 20)
}

/** 子表行 → 已选目标 ID（按行顺序，忽略没有目标的行） */
export function selectedTargets(rows: unknown, kind: DetailKind): string[] {
  if (!Array.isArray(rows)) {
    return []
  }
  return (rows as Row[]).flatMap((row) => {
    const target = row?.[kind.column]
    return typeof target === 'string' && target !== '' ? [target] : []
  })
}

/**
 * 已选目标 → 子表行：目标没变的行沿用原行（保留行 id 与行上的自定义字段，服务端按行 id 对比），
 * 新选的目标是 `id: null` 的新行，不再选中的目标其行不提交即为删除。
 */
export function rebuildRows(targets: string[], existing: unknown, kind: DetailKind): Row[] {
  const kept = new Map<string, Row>()
  if (Array.isArray(existing)) {
    for (const row of existing as Row[]) {
      const target = row?.[kind.column]
      if (typeof target === 'string') {
        kept.set(target, row)
      }
    }
  }
  return [...new Set(targets)].map(
    (target) => kept.get(target) ?? { id: null, [kind.column]: target },
  )
}
