import type { ExportRequest, ListQueryRequest } from '@mes/shared'

import type { ApiClients } from '@/platform/api/api-clients'
import { saveFile } from '@/platform/api/download'
import type { ExportFn, ListQueryFn } from '@/platform/schema-table/types'

/** 工序的业务对象代码（BE-209） */
export const PROCESS_OBJECT = 'basedata.process'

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
