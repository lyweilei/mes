import type { ExportRequest, ListQueryRequest } from '@mes/shared'

import type { ApiClients } from '@/platform/api/api-clients'
import { saveFile } from '@/platform/api/download'
import type { ExportFn, ListQueryFn } from '@/platform/schema-table/types'

/** 设备的业务对象代码（BE-305） */
export const EQUIPMENT_OBJECT = 'basedata.equipment'

/** 后端没给文件名时的下载名 */
const EXPORT_FALLBACK_NAME = 'equipments.xlsx'

/** 设备列表接到 Schema 表格的数据接口（契约 §7.4、§7.5） */
export function equipmentListSource(api: ApiClients): {
  query: ListQueryFn
  exportData: ExportFn
} {
  return {
    query: (request: ListQueryRequest) => api.basedata.queryEquipments(request),
    exportData: async (request: ExportRequest) => {
      saveFile(await api.basedata.exportEquipments(request), EXPORT_FALLBACK_NAME)
    },
  }
}
