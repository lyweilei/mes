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
  /** 缺省表示对象不可删除（如用户只能停用），页面不显示删除按钮 */
  remove?: (id: string) => Promise<void>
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

/** 树形展示（物料分类等自引用对象）：一次取全部记录，按上级字段组树，搜索时展开命中节点的路径 */
export interface RecordTree {
  /** 上级引用字段键，如 `parentId` */
  parentField: string
  /** 树表展示的列（字段键，按序）；缺省取列表 Schema 的列 */
  columns?: readonly string[]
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
  /** 声明后用树形页展示（一次取全部、按上级组树）；不支持与 `workflow` 同用 */
  tree?: RecordTree
  /** 从生成客户端取记录接口 */
  source: (api: ApiClients) => RecordSource
}
