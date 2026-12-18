import type {
  ExportRequest,
  ListQueryRequest,
  ListQueryResponse,
  RecordData,
  SaveRecordRequest,
} from '@mes/shared'
import type { AvailableAction } from '@mes/api-client'

import type { ApiClients } from '@/platform/api/api-clients'

/** 一个业务对象的记录接口（契约 §6、§7）：模块把生成客户端的方法对上即可 */
export interface RecordSource {
  query: (request: ListQueryRequest) => Promise<ListQueryResponse>
  /** 导出文件的下载名；缺省不显示导出 */
  exportData?: (request: ExportRequest) => Promise<void>
  get: (id: string) => Promise<RecordData>
  create: (request: SaveRecordRequest) => Promise<RecordData>
  update: (id: string, request: SaveRecordRequest) => Promise<RecordData>
  remove: (id: string) => Promise<void>
  /** 状态流转：模块声明了 `workflow` 时必填 */
  loadActions?: (id: string) => Promise<AvailableAction[]>
  fire?: (id: string, action: string, version: number) => Promise<RecordData>
}

/** 状态流转配置：状态机动作由后端给出，这里只声明页面处理哪些动作 */
export interface RecordWorkflow {
  /** 状态字段键，如 `status` */
  statusField: string
  /** 页面处理的动作代码 */
  handled: readonly string[]
  /** 需要二次确认的动作 */
  confirm?: readonly string[]
}

/**
 * 记录页配置（BE-408 / FE-406）：新模块的 CRUD 页面不手写，只写这一份映射。
 * 列、筛选、表单控件全部来自后端 Schema；文案按 `ui.<模块>.<对象>.*` 约定取。
 */
export interface RecordPageConfig {
  /** 业务对象代码，如 `sample.voucher` */
  objectCode: string
  /** 权限项前缀，如 `sample.voucher`，按钮用 `.create / .update / .delete` */
  permission: string
  /** 记录主键显示用的字段键，缺省 `code` */
  labelField?: string
  workflow?: RecordWorkflow
  /** 从生成客户端取记录接口 */
  source: (api: ApiClients) => RecordSource
}
