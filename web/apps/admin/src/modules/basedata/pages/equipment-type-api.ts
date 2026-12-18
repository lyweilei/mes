import type { ExportRequest, ListQueryRequest } from '@mes/shared'

import type { ApiClients } from '@/platform/api/api-clients'
import { saveFile } from '@/platform/api/download'
import type { ExportFn, ListQueryFn } from '@/platform/schema-table/types'

/** 设备类型的业务对象代码（BE-305） */
export const EQUIPMENT_TYPE_OBJECT = 'basedata.equipment_type'

/** 后端没给文件名时的下载名 */
const EXPORT_FALLBACK_NAME = 'equipment-types.xlsx'

/** 设备类型列表接到 Schema 表格的数据接口（契约 §7.4、§7.5） */
export function equipmentTypeListSource(api: ApiClients): {
  query: ListQueryFn
  exportData: ExportFn
} {
  return {
    query: (request: ListQueryRequest) => api.basedata.queryEquipmentTypes(request),
    exportData: async (request: ExportRequest) => {
      saveFile(await api.basedata.exportEquipmentTypes(request), EXPORT_FALLBACK_NAME)
    },
  }
}
