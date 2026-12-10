/**
 * Schema 表格与调用方之间的约定。数据接口由页面通过生成的 API 客户端实现后传入（07 规范 §5），
 * 渲染器本身不直接调用后端，因此同一个表格可以接任意业务对象的查询、导出与候选接口。
 */
import type { ExportRequest, ListQueryRequest, ListQueryResponse } from '@mes/shared'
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
}

/** 引用候选查询：`GET {lookupUrl}?keyword=&page=&pageSize=`，路径由后端给出，前端不拼 */
export type ReferenceLookup = (lookupUrl: string, params: LookupParams) => Promise<LookupResult>

/** 表格向筛选控件提供候选查询 */
export const REFERENCE_LOOKUP: InjectionKey<ReferenceLookup | undefined> = Symbol('referenceLookup')
