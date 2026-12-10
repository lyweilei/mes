// 仅开发环境：在内存中模拟列表查询、导出与引用候选接口（FE-006；BE-010 完成后改为联调真实接口）。
// 只为演示筛选面板与分页排序，语义按契约 §7.2 尽量贴近，但不是后端实现的参照。
import responseSample from '@contracts/material.query-response.json'
import {
  compareDecimal,
  getFieldValue,
  isEmptyValue,
  type FilterCondition,
  type JsonValue,
  type ListQueryRequest,
  type ListQueryResponse,
  type RecordData,
} from '@mes/shared'

import type { LookupResult } from '@/platform/schema-table/types'

const sample = responseSample as unknown as ListQueryResponse

const sampleDisplay = sample.items[0]?.display ?? {}
// 第一项的名称取自契约样例（结构件、个），其余为演示用编码
const CATEGORIES = [
  { id: '01939c5e-0000-7000-8000-000000000101', label: String(sampleDisplay.categoryId) },
  { id: '01939c5e-0000-7000-8000-000000000102', label: 'CAT-02' },
  { id: '01939c5e-0000-7000-8000-000000000103', label: 'CAT-03' },
]
const UOMS = [
  { id: '01939c5e-0000-7000-8000-000000000201', label: String(sampleDisplay.uomId) },
  { id: '01939c5e-0000-7000-8000-000000000202', label: 'kg' },
]
const TYPES = ['self_made', 'purchased', 'outsourced', 'phantom']
const STATUSES = ['draft', 'active', 'disabled']
const COLORS = [[], ['red'], ['blue', 'black']]

const pad = (value: number) => String(value).padStart(4, '0')

/** 样例两行 + 生成的若干行，覆盖各种字段类型与空值 */
function generate(): RecordData[] {
  const rows: RecordData[] = []
  for (let index = 1; index <= 86; index++) {
    const category = CATEGORIES[index % CATEGORIES.length] as (typeof CATEGORIES)[number]
    const uom = UOMS[index % UOMS.length] as (typeof UOMS)[number]
    const day = String((index % 28) + 1).padStart(2, '0')
    rows.push({
      id: `01939c5e-7c1a-7b3e-9a40-${pad(index).padStart(12, '0')}`,
      values: {
        code: `M-${pad(index + 200)}`,
        name: `Part ${index}`,
        spec: index % 4 === 0 ? null : `Q235 t=${(index % 5) + 1}.0`,
        categoryId: category.id,
        materialType: TYPES[index % TYPES.length] as string,
        uomId: uom.id,
        status: STATUSES[index % STATUSES.length] as string,
        createdAt: `2026-11-${day}T09:${String(index % 60).padStart(2, '0')}:00+08:00`,
        ext: {
          customer_part_no: index % 3 === 0 ? null : `X${index % 2 === 0 ? 'A' : 'B'}-${index}`,
          safety_stock: `${index * 5}.000`,
          first_supply_date: index % 5 === 0 ? null : `2026-10-${day}`,
          colors: COLORS[index % COLORS.length] as string[],
          is_key_part: index % 2 === 0,
          unit_weight_kg: `${(index % 9) + 1}.250`,
          drawings: index % 6 === 0 ? ['01939c5e-0000-7000-8000-000000000301'] : [],
        },
      },
      display: {
        categoryId: category.label,
        uomId: uom.label,
        ...(index % 6 === 0 ? { 'ext.drawings': [`drawing-${index}.pdf`] } : {}),
      },
    })
  }
  return [...sample.items, ...rows]
}

const ROWS = generate()

const DECIMAL_TEXT = /^-?\d+(\.\d+)?$/
const DATETIME_TEXT = /^\d{4}-\d{2}-\d{2}T/

function compare(a: JsonValue, b: JsonValue): number {
  if (typeof a === 'number' && typeof b === 'number') {
    return a - b
  }
  if (typeof a === 'string' && typeof b === 'string') {
    if (DECIMAL_TEXT.test(a) && DECIMAL_TEXT.test(b)) {
      return compareDecimal(a, b)
    }
    if (DATETIME_TEXT.test(a) && DATETIME_TEXT.test(b)) {
      return Date.parse(a) - Date.parse(b)
    }
  }
  return String(a).localeCompare(String(b))
}

function matches(row: RecordData, condition: FilterCondition): boolean {
  const actual = getFieldValue(row.values, condition.field) ?? null
  const expected = condition.value ?? null
  const list = Array.isArray(actual) ? actual : null
  const lower = (value: JsonValue) => String(value).toLowerCase()
  if (condition.operator === 'isEmpty') {
    return isEmptyValue(actual)
  }
  if (condition.operator === 'isNotEmpty') {
    return !isEmptyValue(actual)
  }
  if (isEmptyValue(actual)) {
    return false
  }
  const set = Array.isArray(expected) ? expected : []
  switch (condition.operator) {
    case 'eq':
      return actual === expected
    case 'ne':
      return actual !== expected
    case 'contains':
      return list ? list.includes(expected) : lower(actual).includes(lower(expected))
    case 'notContains':
      return !lower(actual).includes(lower(expected))
    case 'startsWith':
      return lower(actual).startsWith(lower(expected))
    case 'in':
      return list ? list.some((item) => set.includes(item)) : set.includes(actual)
    case 'notIn':
      return list ? !list.some((item) => set.includes(item)) : !set.includes(actual)
    case 'gt':
      return compare(actual, expected) > 0
    case 'gte':
      return compare(actual, expected) >= 0
    case 'lt':
      return compare(actual, expected) < 0
    case 'lte':
      return compare(actual, expected) <= 0
    case 'between': {
      const [from = null, to = null] = set
      return (
        (from === null || compare(actual, from) >= 0) && (to === null || compare(actual, to) <= 0)
      )
    }
    default:
      return true
  }
}

const delay = () => new Promise((resolve) => setTimeout(resolve, 300))

export async function mockQuery(request: ListQueryRequest): Promise<ListQueryResponse> {
  await delay()
  const filtered = ROWS.filter((row) => (request.filters ?? []).every((c) => matches(row, c)))
  const sort = request.sort?.length ? request.sort : [{ field: 'code', direction: 'asc' as const }]
  const sorted = [...filtered].sort((a, b) => {
    for (const spec of sort) {
      const left = getFieldValue(a.values, spec.field) ?? null
      const right = getFieldValue(b.values, spec.field) ?? null
      // 空值排在最后（两个方向都是）
      if (left === null || right === null) {
        if (left !== right) {
          return left === null ? 1 : -1
        }
        continue
      }
      const result = compare(left, right)
      if (result !== 0) {
        return spec.direction === 'asc' ? result : -result
      }
    }
    return a.id.localeCompare(b.id)
  })
  const page = request.page ?? 1
  const pageSize = request.pageSize ?? 20
  return {
    items: sorted.slice((page - 1) * pageSize, page * pageSize),
    total: sorted.length,
    page,
    pageSize,
  }
}

/** 引用候选：按 lookupUrl 区分物料分类与计量单位 */
export async function mockLookup(
  lookupUrl: string,
  params: { keyword: string; page: number; pageSize: number },
): Promise<LookupResult> {
  await delay()
  const source = lookupUrl.includes('uom') ? UOMS : CATEGORIES
  const items = source.filter((item) =>
    item.label.toLowerCase().includes(params.keyword.toLowerCase()),
  )
  return { items, total: items.length, page: params.page, pageSize: params.pageSize }
}
