import type { ExportRequest, ListQueryRequest } from '@mes/shared'

import type { ApiClients } from '@/platform/api/api-clients'
import { saveFile } from '@/platform/api/download'
import type { ExportFn, ListQueryFn } from '@/platform/schema-table/types'

/** 不良品项的业务对象代码（BE-208） */
export const DEFECT_ITEM_OBJECT = 'basedata.defect_item'

/** 后端没给文件名时的下载名 */
const EXPORT_FALLBACK_NAME = 'defect-items.xlsx'

/** 不良品项列表接到 Schema 表格的数据接口（契约 §7.4、§7.5） */
export function defectItemListSource(api: ApiClients): {
  query: ListQueryFn
  exportData: ExportFn
} {
  return {
    query: (request: ListQueryRequest) => api.basedata.queryDefectItems(request),
    exportData: async (request: ExportRequest) => {
      saveFile(await api.basedata.exportDefectItems(request), EXPORT_FALLBACK_NAME)
    },
  }
}
