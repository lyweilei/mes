import {
  buildFilters,
  checkListQuery,
  type FieldError,
  type FilterCondition,
  type FilterDraft,
  type JsonValue,
  type ListQueryRequest,
  type ListSchema,
  type RecordData,
  type SortSpec,
} from '@mes/shared'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { notifyError } from '@/platform/api/errors'

import { fromTableSort } from './table-columns'
import type { ListQueryFn } from './types'

type Messages = Record<string, JsonValue>

/** 表格的查询状态：筛选草稿 / 已生效条件、排序、分页与结果行；只采用最后一次请求的结果。 */
export function useTableQuery(schema: () => ListSchema, query: () => ListQueryFn) {
  const { t } = useI18n()
  const drafts = shallowRef<FilterDraft[]>([])
  const draftErrors = shallowRef<(FieldError | null)[]>([])
  /** 已生效的条件：最近一次「查询」时提交的条件，翻页、排序、导出都用它 */
  const applied = shallowRef<FilterCondition[]>([])
  const sort = shallowRef<SortSpec[]>([])
  const page = ref(1)
  const pageSize = ref(20)
  const rows = shallowRef<RecordData[]>([])
  const total = ref(0)
  const loading = ref(false)
  const errorTexts = computed(() =>
    draftErrors.value.map((error) =>
      error ? t(error.messageKey, (error.args ?? {}) as Messages) : '',
    ),
  )

  /** 只采用最后一次请求的结果（快速翻页、连续查询时旧响应可能后到） */
  let sequence = 0
  /** 已生效的每页条数：改条数时回到第一页 */
  let appliedPageSize = 0

  async function load() {
    const request: ListQueryRequest = {
      filters: applied.value,
      page: page.value,
      pageSize: pageSize.value,
      ...(sort.value.length > 0 ? { sort: sort.value } : {}),
    }
    if (import.meta.env.DEV) {
      const problems = checkListQuery(schema(), request)
      if (problems.length > 0) {
        console.warn(`[SfTable] ${schema().listCode} query problems`, problems)
      }
    }
    const current = ++sequence
    loading.value = true
    try {
      const response = await query()(request)
      if (current === sequence) {
        rows.value = response.items
        total.value = response.total
      }
    } catch (error) {
      // 查询失败保留当前行，只提示；过期的请求失败不提示
      if (current === sequence) {
        notifyError(error, t)
      }
    } finally {
      if (current === sequence) {
        loading.value = false
      }
    }
  }

  /** 按筛选面板的条件从第一页查询；有条件的值不合法时只显示错误、不查询 */
  function search(): Promise<void> {
    const { filters, errors } = buildFilters(schema(), drafts.value)
    draftErrors.value = errors
    if (errors.some((error) => error !== null)) {
      return Promise.resolve()
    }
    applied.value = filters
    page.value = 1
    return load()
  }

  function reset(): Promise<void> {
    drafts.value = []
    return search()
  }

  function onSortChange({ field, order }: { field: string; order: string | null }) {
    sort.value = fromTableSort(field, order)
    page.value = 1
    void load()
  }

  function onPaginationChange() {
    if (pageSize.value !== appliedPageSize) {
      appliedPageSize = pageSize.value
      page.value = 1
    }
    void load()
  }

  /** 换 Schema 时：清空条件与分页，按新 Schema 的默认值重置 */
  function resetFor(next: ListSchema) {
    drafts.value = []
    draftErrors.value = []
    applied.value = []
    sort.value = [...(next.defaultSort ?? [])]
    page.value = 1
    pageSize.value = next.defaultPageSize
    appliedPageSize = next.defaultPageSize
  }

  return {
    drafts,
    draftErrors,
    applied,
    sort,
    page,
    pageSize,
    rows,
    total,
    loading,
    errorTexts,
    load,
    search,
    reset,
    onSortChange,
    onPaginationChange,
    resetFor,
  }
}
