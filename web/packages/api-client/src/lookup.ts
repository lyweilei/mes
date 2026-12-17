import type { ProblemDetails } from './generated/client'

/** 候选项（契约 §3.4 / §3.5） */
export interface LookupItem {
  id: string
  label: string
  attrs?: Record<string, unknown> | null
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
  /** reference.params 解析出的附加查询参数；值为数组时重复同名参数 */
  extra?: Record<string, string | string[]>
}

export type Lookup = (lookupUrl: string, params: LookupParams) => Promise<LookupResult>

/**
 * 引用候选查询（契约 §3.4，ADR 0064）：`GET {lookupUrl}?keyword=&page=&pageSize=&…`，路径由后端 Schema 给出。
 * 这是唯一允许手写请求的地方（规范 07 §5 的例外）：只接受同源 `/api/` 开头的相对路径，其他一律拒绝，
 * 避免 Schema 里的地址被用来请求别处。失败时与生成的客户端一致，抛出 ProblemDetails 响应体。
 */
export function createLookup(
  http: { fetch(url: RequestInfo, init?: RequestInit): Promise<Response> },
  baseUrl = '',
): Lookup {
  return async (lookupUrl, params) => {
    if (!/^\/api\/[A-Za-z0-9_\-./]*$/.test(lookupUrl) || lookupUrl.includes('..')) {
      throw new Error(`Invalid lookup url: ${lookupUrl}`)
    }
    const query = new URLSearchParams({
      keyword: params.keyword,
      page: String(params.page),
      pageSize: String(params.pageSize),
    })
    for (const [key, value] of Object.entries(params.extra ?? {})) {
      for (const item of Array.isArray(value) ? value : [value]) {
        query.append(key, item)
      }
    }
    const response = await http.fetch(`${baseUrl}${lookupUrl}?${query.toString()}`, {
      method: 'GET',
      headers: { Accept: 'application/json' },
    })
    const body: unknown = await response.json().catch(() => null)
    if (!response.ok) {
      throw (body as ProblemDetails | null) ?? new Error(`Lookup failed: ${response.status}`)
    }
    return body as LookupResult
  }
}
