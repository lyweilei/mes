/**
 * 列表筛选条件与查询 / 导出请求的组装（契约 §7）。
 * 筛选面板编辑的是「草稿」：字段、运算符、值可以尚未填完；查询时只提交填写完整的条件，
 * 手工输入的值（整数、小数、日期等）按契约 §4.3 的类型规则检查，不合法的条件给出字段错误、不提交。
 */
import { MAX_IN_VALUES, effectiveType } from './contract'
import type {
  ExportRequest,
  FieldError,
  FilterCondition,
  FilterOperator,
  FormFieldSchema,
  JsonValue,
  ListFieldSchema,
  ListSchema,
  SortSpec,
} from './types'
import { isEmptyValue, validateField } from './validation'

/** 筛选面板中的一条条件（可能尚未填完） */
export interface FilterDraft {
  field: string
  operator: FilterOperator
  value?: JsonValue
}

/** in / notIn 超过取值上限时的错误码（只在前端出现，不提交给后端） */
export const FILTER_TOO_MANY_VALUES = 'filter.too_many_values'

/** 不需要值的运算符 */
export function isValuelessOperator(operator: FilterOperator): boolean {
  return operator === 'isEmpty' || operator === 'isNotEmpty'
}

/** 取值为数组的运算符：in / notIn 为集合，between 为 [from, to] */
export function isListOperator(operator: FilterOperator): boolean {
  return operator === 'in' || operator === 'notIn'
}

/** 字段的可筛选运算符（Schema 下发的 operators，第一项为默认） */
export function filterOperatorsOf(field: ListFieldSchema): readonly FilterOperator[] {
  return field.filterable === true ? (field.operators ?? []) : []
}

/** 按字段默认运算符新建一条草稿 */
export function createFilterDraft(field: ListFieldSchema): FilterDraft {
  const [operator = 'eq'] = filterOperatorsOf(field)
  return { field: field.key, operator, value: emptyFilterValue(operator) }
}

/** 运算符对应的空值：in / notIn 为空数组，between 为 [null, null]，其余为 null */
export function emptyFilterValue(operator: FilterOperator): JsonValue {
  if (isListOperator(operator)) {
    return []
  }
  return operator === 'between' ? [null, null] : null
}

/** 草稿是否已填完整：不需要值，或值非空（between 至少一端有值） */
export function isFilterComplete(draft: FilterDraft): boolean {
  if (isValuelessOperator(draft.operator)) {
    return true
  }
  if (draft.operator === 'between') {
    return Array.isArray(draft.value) && draft.value.some((item) => !isEmptyValue(item))
  }
  return !isEmptyValue(draft.value)
}

/**
 * 单值按字段类型检查（契约 §7.2：单值的类型与字段值类型一致，多选的单值是一个选项值）。
 * 用表单的值校验规则（不含必填与 rules）；停用的选项可以用来筛选已有数据，因此按「保留原值」处理。
 */
function checkScalar(field: ListFieldSchema, value: JsonValue): FieldError | null {
  const type = effectiveType(field)
  const probe: FormFieldSchema = {
    key: field.key,
    source: field.source,
    type: type === 'multiSelect' ? 'select' : type === 'multiReference' ? 'reference' : type,
    options: field.options,
    scale: field.scale,
  }
  return validateField(probe, value, { original: value })
}

function toCondition(
  field: ListFieldSchema,
  draft: FilterDraft,
): { condition: FilterCondition } | { error: FieldError } {
  const { operator } = draft
  if (isValuelessOperator(operator)) {
    return { condition: { field: field.key, operator } }
  }

  const items = Array.isArray(draft.value) ? draft.value : []
  if (isListOperator(operator) && items.length > MAX_IN_VALUES) {
    return {
      error: {
        field: field.key,
        code: FILTER_TOO_MANY_VALUES,
        messageKey: 'ui.kernel.schema_table.filter.too_many_values',
        args: { max: MAX_IN_VALUES },
      },
    }
  }

  let value: JsonValue
  let scalars: JsonValue[]
  if (operator === 'between') {
    const [from = null, to = null] = items.map((item) => (isEmptyValue(item) ? null : item))
    value = [from, to]
    scalars = [from, to].filter((item) => item !== null)
  } else if (isListOperator(operator)) {
    value = [...new Set(items)]
    scalars = value
  } else {
    value = draft.value ?? null
    scalars = [value]
  }

  for (const scalar of scalars) {
    const error = checkScalar(field, scalar)
    if (error) {
      return { error }
    }
  }
  return { condition: { field: field.key, operator, value } }
}

export interface FilterBuildResult {
  /** 可以提交的条件（契约 §7.1，条件之间为「且」） */
  filters: FilterCondition[]
  /** 与草稿一一对应的错误；null 表示该条没有问题（已提交或因未填完被忽略） */
  errors: (FieldError | null)[]
}

/**
 * 把草稿转为查询条件。字段不存在、不可筛选、运算符不允许的草稿静默丢弃
 * （与视图加载时丢弃失效条件的规则一致，契约 §5.3）；未填完的忽略；值不合法的给出错误。
 */
export function buildFilters(
  schema: ListSchema,
  drafts: readonly FilterDraft[],
): FilterBuildResult {
  const fields = new Map(schema.fields.map((field) => [field.key, field]))
  const filters: FilterCondition[] = []
  const errors = drafts.map((draft): FieldError | null => {
    const field = fields.get(draft.field)
    if (!field || !filterOperatorsOf(field).includes(draft.operator) || !isFilterComplete(draft)) {
      return null
    }
    const result = toCondition(field, draft)
    if ('error' in result) {
      return result.error
    }
    filters.push(result.condition)
    return null
  })
  return { filters, errors }
}

/**
 * 导出请求（契约 §7.5）：条件与排序同列表查询；列取用户当前可见列中可导出的字段，顺序不变。
 */
export function toExportRequest(
  schema: ListSchema,
  filters: readonly FilterCondition[],
  sort: readonly SortSpec[],
  visibleColumns: readonly string[],
): ExportRequest {
  const exportable = new Set(
    schema.fields.filter((field) => field.exportable !== false).map((field) => field.key),
  )
  const request: ExportRequest = {
    filters: [...filters],
    columns: visibleColumns.filter((key) => exportable.has(key)),
  }
  return sort.length > 0 ? { ...request, sort: [...sort] } : request
}
