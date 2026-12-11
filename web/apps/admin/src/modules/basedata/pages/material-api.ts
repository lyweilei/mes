import type { ExportRequest, ListQueryRequest } from '@mes/shared'

import type { ApiClients } from '@/platform/api/api-clients'
import { saveFile } from '@/platform/api/download'
import type { ExportFn, ListQueryFn } from '@/platform/schema-table/types'

/** 物料的业务对象代码（BE-012） */
export const MATERIAL_OBJECT = 'basedata.material'

/** 后端没给文件名时的下载名 */
const EXPORT_FALLBACK_NAME = 'materials.xlsx'

/** 物料列表接到 Schema 表格的数据接口（契约 §7.4、§7.5）：查询结果原样交给表格，导出文件交给浏览器下载 */
export function materialListSource(api: ApiClients): { query: ListQueryFn; exportData: ExportFn } {
  return {
    query: (request: ListQueryRequest) => api.basedata.queryMaterials(request),
    exportData: async (request: ExportRequest) => {
      saveFile(await api.basedata.exportMaterials(request), EXPORT_FALLBACK_NAME)
    },
  }
}
