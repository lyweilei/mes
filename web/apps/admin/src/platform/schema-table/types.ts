/**
 * Schema 表格与调用方之间的约定。数据接口由页面通过生成的 API 客户端实现后传入（07 规范 §5），
 * 渲染器本身不直接调用后端，因此同一个表格可以接任意业务对象的查询、导出与候选接口。
 */
import type {
  ExportRequest,
  FilterCondition,
  FilterDraft,
  ListColumn,
  ListQueryRequest,
  ListQueryResponse,
  JsonValue,
  ListView,
  RecordData,
  SortSpec,
} from '@mes/shared'
import type { ListViewSettings } from '@mes/api-client'
import type { InjectionKey } from 'vue'

/** 列表查询：`POST /api/{模块}/{资源}/query`（契约 §7.4） */
export type ListQueryFn = (request: ListQueryRequest) => Promise<ListQueryResponse>

/**
 * 导出结果（契约 §7.5）：同步导出时文件已由调用方交给浏览器下载，返回空；
 * 超过同步行数时后端返回 202，调用方返回任务号，表格提示到任务中心下载
 */
export type ExportResult = { taskId: string } | void

/** 导出：`POST /api/{模块}/{资源}/export` */
export type ExportFn = (request: ExportRequest) => Promise<ExportResult>

/** 引用候选项（契约 §3.4 ReferenceOptions.lookupUrl 的返回） */
export interface LookupItem {
  id: string
  label: string
  /** 候选项属性（契约 §3.5）：fill 带出的来源、数量舍入的 scale / roundingRule */
  attrs?: Record<string, JsonValue> | null
}

export interface LookupResult {
  items: LookupItem[]
  total: number
  page: number
  pageSize: number
}

export interface LookupParams {
  keyword: string
  page: number
  pageSize: number
  /** reference.params 解析出的附加查询参数；值为数组时重复同名参数（契约 §3.5） */
  extra?: Record<string, string | string[]>
}

/** 引用候选查询：`GET {lookupUrl}?keyword=&page=&pageSize=`，路径由后端给出，前端不拼 */
export type ReferenceLookup = (lookupUrl: string, params: LookupParams) => Promise<LookupResult>

/** 表格向筛选控件提供候选查询 */
export const REFERENCE_LOOKUP: InjectionKey<ReferenceLookup | undefined> = Symbol('referenceLookup')

/** 一个视图的内容：列（顺序、宽度、冻结）、筛选与排序（契约 §5.3） */
export interface ViewSnapshot {
  settings?: ListViewSettings | null
  columns: ListColumn[]
  filters: FilterCondition[]
  sort: SortSpec[]
}

/** 已保存的视图；`editable` 为当前用户能否修改 / 删除，`version` 修改时带回 */
export interface SavedView extends ListView {
  settings?: ListViewSettings | null
  version: number
  editable: boolean
}

/** 视图接口（`/api/kernel/list-views/{objectCode}`），由页面用生成的客户端实现；表格不直接调用后端 */
export interface TableViews {
  list(): Promise<SavedView[]>
  create(name: string, scope: ListView['scope'], snapshot: ViewSnapshot): Promise<SavedView>
  /** 覆盖保存：名称与范围不变，内容换成快照 */
  overwrite(view: SavedView, snapshot: ViewSnapshot): Promise<SavedView>
  remove(view: SavedView): Promise<void>
}

/** SfTable 的插槽：filters 替换默认筛选面板，其余是工具栏与行操作 */
export interface SfTableSlots {
  filters?: (props: {
    drafts: FilterDraft[]
    errors: string[]
    update: (drafts: FilterDraft[]) => void
    search: () => Promise<void>
    reset: () => Promise<void>
    snapshot: () => ViewSnapshot | null
    applyView: (view: SavedView | null) => void
    rows: RecordData[]
    total: number
    applied: FilterCondition[]
  }) => unknown
  toolbar?: () => unknown
  /** 工具栏下方的独立一行（提示、配额等） */
  afterToolbar?: () => unknown
  afterExport?: () => unknown
  toolbarEnd?: () => unknown
  selection?: (props: { canExport: boolean; exportSelected: () => void }) => unknown
  rowActions?: (props: { row: RecordData }) => unknown
}
