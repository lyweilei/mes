/**
 * Schema 契约的结构性检查（契约 §9），与后端 Platform.Kernel.Schemas.SchemaChecker 实现同一组约束、
 * 给出相同的问题文本（`路径: 问题`，只给开发看）。返回空数组表示通过。
 * 用途：渲染器开发时校验模拟数据；运行时可在开发模式下检查后端下发的 Schema。
 */
import {
  MAX_IN_VALUES,
  MAX_PAGE_SIZE,
  SCHEMA_MAJOR_VERSION,
  effectiveType,
  isSortableType,
  isSupportedSchemaVersion,
  operatorsFor,
} from './contract'
import type {
  ExportRequest,
  FieldBase,
  FieldRules,
  FieldType,
  FilterCondition,
  FilterOperator,
  FormDetail,
  FormFieldSchema,
  FormSchema,
  JsonValue,
  ListFieldSchema,
  ListQueryRequest,
  ListSchema,
  QuantityOptions,
  SortSpec,
} from './types'

const MAX_SAFE_INTEGER = 9007199254740991

const SYSTEM_KEY = /^[a-z][a-zA-Z0-9]*$/
const CUSTOM_KEY = /^ext\.[a-z][a-z0-9_]{0,39}$/
const OBJECT_CODE = /^[a-z][a-z0-9]*(\.[a-z][a-z0-9_]*)+$/
const SNAKE_CODE = /^[a-z][a-z0-9_]*$/
const RESOURCE_KEY = /^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$/
const DECIMAL = /^-?\d{1,12}(\.\d{1,6})?$/
const INTEGER_STRING = /^-?\d{1,16}$/
const DATE = /^\d{4}-\d{2}-\d{2}$/
const DATETIME = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})$/
const UUID = /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/
const FORMULA_RESULT_TYPES: readonly FieldType[] = [
  'text',
  'integer',
  'decimal',
  'date',
  'datetime',
  'switch',
]

/** 检查表单 Schema */
export function checkFormSchema(schema: FormSchema): string[] {
  const problems: string[] = []

  checkHeader(problems, schema.schemaVersion, schema.objectCode, schema.revision)
  checkCode(problems, 'formCode', schema.formCode, OBJECT_CODE)
  checkColumns(problems, 'columns', schema.columns)

  const fields = checkFormFields(problems, 'fields', schema.fields)

  const placed = new Set<string>()
  const groupCodes = new Set<string>()
  for (const group of schema.groups) {
    const path = `groups[${group.code}]`
    checkCode(problems, `${path}.code`, group.code, SNAKE_CODE)
    if (groupCodes.has(group.code)) {
      problems.push(`${path}: duplicate group code`)
    }
    groupCodes.add(group.code)

    checkText(problems, path, group.titleKey, group.title, 'title')
    if (group.columns != null) {
      checkColumns(problems, `${path}.columns`, group.columns)
    }

    const effectiveColumns = group.columns ?? schema.columns
    for (const key of group.fields) {
      const field = fields.get(key)
      if (!field) {
        problems.push(`${path}: unknown field '${key}'`)
        continue
      }

      if (placed.has(key)) {
        problems.push(`${path}: field '${key}' is placed in more than one group`)
      }
      placed.add(key)

      if (field.span != null && field.span > effectiveColumns) {
        problems.push(
          `fields[${key}].span: ${field.span} exceeds group columns ${effectiveColumns}`,
        )
      }
    }
  }

  for (const key of fields.keys()) {
    if (!placed.has(key)) {
      problems.push(`fields[${key}]: not placed in any group`)
    }
  }

  for (const field of schema.fields) {
    checkFieldPaths(problems, `fields[${field.key}]`, field, fields, null)
  }

  const detailKeys = new Set<string>()
  for (const detail of schema.details ?? []) {
    const path = `details[${detail.key}]`
    checkCode(problems, `${path}.key`, detail.key, SYSTEM_KEY)
    if (detailKeys.has(detail.key) || fields.has(detail.key)) {
      problems.push(`${path}: duplicate key`)
    }
    detailKeys.add(detail.key)

    checkCode(problems, `${path}.objectCode`, detail.objectCode, OBJECT_CODE)
    checkText(problems, path, detail.titleKey, detail.title, 'title')
    const columns = checkFormFields(problems, `${path}.fields`, detail.fields)
    checkPicker(problems, path, detail)
    const { minRows, maxRows } = detail
    if (
      (minRows != null && minRows < 0) ||
      (maxRows != null && maxRows < 1) ||
      (minRows != null && maxRows != null && minRows > maxRows)
    ) {
      problems.push(`${path}: invalid minRows / maxRows`)
    }

    for (const column of detail.fields) {
      checkFieldPaths(problems, `${path}.fields[${column.key}]`, column, fields, columns)
    }
  }

  return problems
}

/** 检查列表 Schema */
export function checkListSchema(schema: ListSchema): string[] {
  const problems: string[] = []

  checkHeader(problems, schema.schemaVersion, schema.objectCode, schema.revision)
  checkCode(problems, 'listCode', schema.listCode, OBJECT_CODE)

  const fields = new Map<string, ListFieldSchema>()
  for (const field of schema.fields) {
    const path = `fields[${field.key}]`
    if (fields.has(field.key)) {
      problems.push(`${path}: duplicate key`)
    } else {
      fields.set(field.key, field)
    }

    checkFieldBase(problems, path, field)

    if (field.sortable === true && !isSortableType(effectiveType(field))) {
      problems.push(`${path}: type '${field.type}' cannot be sortable`)
    }

    const operators = field.operators ?? []
    if (field.filterable === true && operators.length === 0) {
      problems.push(`${path}: filterable field requires operators`)
    }

    if (field.filterable !== true && operators.length > 0) {
      problems.push(`${path}: operators given but field is not filterable`)
    }

    if (new Set(operators).size !== operators.length) {
      problems.push(`${path}: duplicate operators`)
    }

    const allowed = operatorsFor(field)
    for (const op of operators.filter((op) => !allowed.includes(op))) {
      problems.push(`${path}: operator '${op}' is not allowed for type '${effectiveType(field)}'`)
    }
  }

  const columnKeys = new Set<string>()
  for (const column of schema.columns) {
    const path = `columns[${column.key}]`
    if (!fields.has(column.key)) {
      problems.push(`${path}: unknown field`)
    }

    if (columnKeys.has(column.key)) {
      problems.push(`${path}: duplicate column`)
    }
    columnKeys.add(column.key)

    if (column.width != null && column.width <= 0) {
      problems.push(`${path}.width: must be positive`)
    }
  }

  checkSort(problems, 'defaultSort', schema.defaultSort, fields)

  if (
    schema.pageSizes.length === 0 ||
    schema.pageSizes.some((size) => size < 1 || size > MAX_PAGE_SIZE)
  ) {
    problems.push(`pageSizes: must be non-empty and within 1..${MAX_PAGE_SIZE}`)
  }

  if (!schema.pageSizes.includes(schema.defaultPageSize)) {
    problems.push('defaultPageSize: must be one of pageSizes')
  }

  if (schema.export.syncMaxRows < 1) {
    problems.push('export.syncMaxRows: must be positive')
  }

  return problems
}

/** 按列表 Schema 检查查询请求：筛选字段白名单、运算符、值的形式、排序字段、分页范围（契约 §7） */
export function checkListQuery(schema: ListSchema, request: ListQueryRequest): string[] {
  const problems: string[] = []
  const fields = toLookup(schema)

  checkFilters(problems, request.filters, fields)
  checkSort(problems, 'sort', request.sort, fields)

  if (request.page != null && request.page < 1) {
    problems.push('page: must be >= 1')
  }

  if (request.pageSize != null && (request.pageSize < 1 || request.pageSize > MAX_PAGE_SIZE)) {
    problems.push(`pageSize: must be within 1..${MAX_PAGE_SIZE}`)
  }

  return problems
}

/** 按列表 Schema 检查导出请求（契约 §7.5） */
export function checkExport(schema: ListSchema, request: ExportRequest): string[] {
  const problems: string[] = []
  const fields = toLookup(schema)

  if (!schema.export.enabled) {
    problems.push('export: not enabled')
  }

  checkFilters(problems, request.filters, fields)
  checkSort(problems, 'sort', request.sort, fields)

  const seen = new Set<string>()
  for (const key of request.columns ?? []) {
    const field = fields.get(key)
    if (!field) {
      problems.push(`columns[${key}]: unknown field`)
    } else if (field.exportable === false) {
      problems.push(`columns[${key}]: field is not exportable`)
    }

    if (seen.has(key)) {
      problems.push(`columns[${key}]: duplicate column`)
    }
    seen.add(key)
  }

  return problems
}

/**
 * 比较两个十进制字符串（不经过浮点），返回 -1 / 0 / 1。
 * 调用方保证两者都形如 `-?\d+(\.\d+)?`。
 */
export function compareDecimal(a: string, b: string): number {
  const parse = (s: string) => {
    const negative = s.startsWith('-')
    const [intPart = '', fracPart = ''] = (negative ? s.slice(1) : s).split('.')
    const int = intPart.replace(/^0+/, '')
    const frac = fracPart.replace(/0+$/, '')
    const isZero = int === '' && frac === ''
    return { negative: negative && !isZero, int, frac }
  }
  const x = parse(a)
  const y = parse(b)
  if (x.negative !== y.negative) {
    return x.negative ? -1 : 1
  }
  const sign = x.negative ? -1 : 1
  if (x.int.length !== y.int.length) {
    return x.int.length > y.int.length ? sign : -sign
  }
  const width = Math.max(x.frac.length, y.frac.length)
  const left = x.int + x.frac.padEnd(width, '0')
  const right = y.int + y.frac.padEnd(width, '0')
  return left === right ? 0 : left > right ? sign : -sign
}

function toLookup(schema: ListSchema): Map<string, ListFieldSchema> {
  const map = new Map<string, ListFieldSchema>()
  for (const field of schema.fields) {
    if (!map.has(field.key)) {
      map.set(field.key, field)
    }
  }
  return map
}

function checkHeader(
  problems: string[],
  schemaVersion: string,
  objectCode: string,
  revision: string,
): void {
  if (!isSupportedSchemaVersion(schemaVersion)) {
    problems.push(
      `schemaVersion: '${schemaVersion}' is not supported (expected ${SCHEMA_MAJOR_VERSION}.x)`,
    )
  }

  checkCode(problems, 'objectCode', objectCode, OBJECT_CODE)
  if (!revision?.trim()) {
    problems.push('revision: must not be empty')
  }
}

function checkFormFields(
  problems: string[],
  basePath: string,
  fields: FormFieldSchema[],
): Map<string, FormFieldSchema> {
  const result = new Map<string, FormFieldSchema>()
  for (const field of fields) {
    const path = `${basePath}[${field.key}]`
    if (result.has(field.key)) {
      problems.push(`${path}: duplicate key`)
    } else {
      result.set(field.key, field)
    }

    checkFieldBase(problems, path, field)

    if (field.span != null && field.span < 1) {
      problems.push(`${path}.span: must be >= 1`)
    }

    if (field.width != null && field.width < 1) {
      problems.push(`${path}.width: must be >= 1`)
    }

    if (field.type === 'formula' && field.required === true) {
      problems.push(`${path}: formula field cannot be required`)
    }

    if (
      field.defaultValue != null &&
      (field.type === 'formula' || !isValidValue(field, field.defaultValue))
    ) {
      problems.push(`${path}.defaultValue: does not match type '${field.type}'`)
    }

    if (field.rules) {
      checkRules(problems, `${path}.rules`, field.type, field.rules)
    }
  }
  return result
}

function checkFieldBase(problems: string[], path: string, field: FieldBase): void {
  const keyPattern = field.source === 'custom' ? CUSTOM_KEY : SYSTEM_KEY
  if (!keyPattern.test(field.key)) {
    problems.push(`${path}.key: invalid key for source '${field.source}'`)
  }

  checkText(problems, path, field.labelKey, field.label, 'label')

  if (field.type === 'select' || field.type === 'multiSelect') {
    const options = field.options ?? []
    if (options.length === 0) {
      problems.push(`${path}.options: required for type '${field.type}'`)
    }

    if (new Set(options.map((option) => option.value)).size !== options.length) {
      problems.push(`${path}.options: duplicate values`)
    }

    for (const option of options) {
      checkText(
        problems,
        `${path}.options[${option.value}]`,
        option.labelKey,
        option.label,
        'label',
      )
    }
  } else if (field.options != null) {
    problems.push(`${path}.options: not allowed for type '${field.type}'`)
  }

  checkPresence(
    problems,
    path,
    'reference',
    field.reference != null,
    field.type === 'reference' || field.type === 'multiReference',
    field.type,
  )
  checkPresence(
    problems,
    path,
    'formula',
    field.formula != null,
    field.type === 'formula',
    field.type,
  )
  if (field.attachment != null && field.type !== 'attachment' && field.type !== 'image') {
    problems.push(`${path}.attachment: not allowed for type '${field.type}'`)
  }

  if (field.reference) {
    checkCode(problems, `${path}.reference.objectCode`, field.reference.objectCode, OBJECT_CODE)
    if (!field.reference.lookupUrl.startsWith('/api/')) {
      problems.push(`${path}.reference.lookupUrl: must start with /api/`)
    }
  }

  if (field.formula && !FORMULA_RESULT_TYPES.includes(field.formula.resultType)) {
    problems.push(`${path}.formula.resultType: '${field.formula.resultType}' is not allowed`)
  }

  if (field.scale != null) {
    if (effectiveType(field) !== 'decimal' && effectiveType(field) !== 'money') {
      problems.push(`${path}.scale: only allowed for decimal / money`)
    } else if (field.scale < 0 || field.scale > 6) {
      problems.push(`${path}.scale: must be within 0..6`)
    }
  }

  if (field.quantity) {
    checkQuantity(problems, path, field.type, field.quantity)
  }
}

const ROUNDING_RULES: readonly string[] = ['half_up', 'up', 'down']

function checkQuantity(
  problems: string[],
  path: string,
  type: FieldType,
  quantity: QuantityOptions,
): void {
  if (type !== 'decimal') {
    problems.push(`${path}.quantity: only allowed for decimal`)
  }

  const hasUnitFrom = quantity.unitFrom != null
  const hasFixed = quantity.scale != null || quantity.roundingRule != null
  if (
    hasUnitFrom === hasFixed ||
    (hasFixed && (quantity.scale == null || quantity.roundingRule == null))
  ) {
    problems.push(`${path}.quantity: give either unitFrom, or both scale and roundingRule`)
  }

  if (quantity.scale != null && (quantity.scale < 0 || quantity.scale > 6)) {
    problems.push(`${path}.quantity.scale: must be within 0..6`)
  }

  if (quantity.roundingRule != null && !ROUNDING_RULES.includes(quantity.roundingRule)) {
    problems.push(`${path}.quantity.roundingRule: '${quantity.roundingRule}' is not supported`)
  }
}

/**
 * 字段路径（契约 §3.5）：fill 的目标、params 与 quantity.unitFrom 的来源必须指向本表单中存在的字段；
 * `row.` 前缀指同一行的列，只能用于子表列（rowFields 非空）。
 */
function checkFieldPaths(
  problems: string[],
  path: string,
  field: FormFieldSchema,
  headerFields: Map<string, FormFieldSchema>,
  rowFields: Map<string, FormFieldSchema> | null,
): void {
  for (const [target, attribute] of Object.entries(field.reference?.fill ?? {})) {
    if (!SYSTEM_KEY.test(attribute)) {
      problems.push(`${path}.reference.fill: invalid attribute name '${attribute}'`)
    }

    const resolved = resolvePath(
      problems,
      `${path}.reference.fill`,
      target,
      headerFields,
      rowFields,
    )
    if (resolved && (resolved === field || resolved.type === 'formula')) {
      problems.push(
        `${path}.reference.fill: target '${target}' cannot be the field itself or a formula field`,
      )
    }
  }

  for (const [name, source] of Object.entries(field.reference?.params ?? {})) {
    if (!SYSTEM_KEY.test(name)) {
      problems.push(`${path}.reference.params: invalid parameter name '${name}'`)
    }

    resolvePath(problems, `${path}.reference.params`, source, headerFields, rowFields)
  }

  const unitFrom = field.quantity?.unitFrom
  if (unitFrom != null) {
    const resolved = resolvePath(
      problems,
      `${path}.quantity.unitFrom`,
      unitFrom,
      headerFields,
      rowFields,
    )
    if (resolved && resolved.type !== 'reference') {
      problems.push(`${path}.quantity.unitFrom: '${unitFrom}' is not a reference field`)
    }
  }
}

function resolvePath(
  problems: string[],
  path: string,
  fieldPath: string,
  headerFields: Map<string, FormFieldSchema>,
  rowFields: Map<string, FormFieldSchema> | null,
): FormFieldSchema | undefined {
  const rowPrefix = 'row.'
  let resolved: FormFieldSchema | undefined
  if (fieldPath.startsWith(rowPrefix)) {
    if (!rowFields) {
      problems.push(`${path}: 'row.' path '${fieldPath}' is only allowed in detail fields`)
      return undefined
    }

    resolved = rowFields.get(fieldPath.slice(rowPrefix.length))
  } else {
    resolved = headerFields.get(fieldPath)
  }

  if (!resolved) {
    problems.push(`${path}: unknown field '${fieldPath}'`)
  }

  return resolved
}

function checkRules(problems: string[], path: string, type: FieldType, rules: FieldRules): void {
  const isText = type === 'text' || type === 'textarea'
  const isNumber = type === 'integer' || type === 'decimal' || type === 'money'
  const { minLength, maxLength, min, max, pattern } = rules

  if ((minLength != null || maxLength != null) && !isText) {
    problems.push(`${path}: minLength / maxLength only allowed for text / textarea`)
  }

  if (
    (minLength != null && minLength < 0) ||
    (maxLength != null && maxLength < 1) ||
    (minLength != null && maxLength != null && minLength > maxLength)
  ) {
    problems.push(`${path}: invalid minLength / maxLength`)
  }

  if ((min != null || max != null) && !isNumber) {
    problems.push(`${path}: min / max only allowed for integer / decimal`)
  }

  const boundPattern = type === 'integer' ? INTEGER_STRING : DECIMAL
  if (min != null && !boundPattern.test(min)) {
    problems.push(`${path}.min: '${min}' is not a valid ${type}`)
  }

  if (max != null && !boundPattern.test(max)) {
    problems.push(`${path}.max: '${max}' is not a valid ${type}`)
  }

  const numeric = /^-?\d+(\.\d+)?$/
  if (min != null && max != null && numeric.test(min) && numeric.test(max)) {
    if (compareDecimal(min, max) > 0) {
      problems.push(`${path}: min is greater than max`)
    }
  }

  if (pattern != null) {
    if (type !== 'text') {
      problems.push(`${path}.pattern: only allowed for text`)
    }

    try {
      new RegExp(`^(?:${pattern})$`)
    } catch {
      problems.push(`${path}.pattern: not a valid ECMAScript regular expression`)
    }
  }
}

function checkFilters(
  problems: string[],
  filters: FilterCondition[] | null | undefined,
  fields: Map<string, ListFieldSchema>,
): void {
  ;(filters ?? []).forEach((condition, index) => {
    const path = `filters[${index}]`
    const field = fields.get(condition.field)
    if (!field || field.filterable !== true) {
      problems.push(`${path}: field '${condition.field}' is not filterable`)
      return
    }

    if (!field.operators?.includes(condition.operator)) {
      problems.push(
        `${path}: operator '${condition.operator}' is not allowed for field '${condition.field}'`,
      )
      return
    }

    if (!isValidFilterValue(field, condition.operator, condition.value)) {
      problems.push(`${path}.value: invalid value for operator '${condition.operator}'`)
    }
  })
}

function checkSort(
  problems: string[],
  basePath: string,
  sort: SortSpec[] | null | undefined,
  fields: Map<string, ListFieldSchema>,
): void {
  const seen = new Set<string>()
  for (const spec of sort ?? []) {
    const path = `${basePath}[${spec.field}]`
    if (fields.get(spec.field)?.sortable !== true) {
      problems.push(`${path}: field is not sortable`)
    }

    if (seen.has(spec.field)) {
      problems.push(`${path}: duplicate sort field`)
    }
    seen.add(spec.field)
  }
}

function isValidFilterValue(
  field: FieldBase,
  op: FilterOperator,
  value: JsonValue | undefined,
): boolean {
  switch (op) {
    case 'isEmpty':
    case 'isNotEmpty':
      return value == null
    case 'in':
    case 'notIn':
      return (
        Array.isArray(value) &&
        value.length >= 1 &&
        value.length <= MAX_IN_VALUES &&
        value.every((item) => isValidScalar(field, item))
      )
    case 'between':
      return (
        Array.isArray(value) &&
        value.length === 2 &&
        value.every((item) => item === null || isValidScalar(field, item))
      )
    default:
      return value != null && isValidScalar(field, value)
  }
}

/** 筛选里的「单值」：多选取一个选项值，其余同字段值（契约 §7.2） */
function isValidScalar(field: FieldBase, value: JsonValue): boolean {
  switch (effectiveType(field)) {
    case 'multiSelect':
      return isOptionValue(field, value)
    case 'multiReference':
      return typeof value === 'string' && UUID.test(value)
    case 'attachment':
    case 'image':
      return false
    default:
      return isValidValue(field, value)
  }
}

/** 字段值的 JSON 形式是否符合类型（契约 §3.1），不检查必填、长度等规则 */
function isValidValue(field: FieldBase, value: JsonValue): boolean {
  switch (effectiveType(field)) {
    case 'text':
    case 'textarea':
      return typeof value === 'string'
    case 'integer':
      return (
        typeof value === 'number' && Number.isInteger(value) && Math.abs(value) <= MAX_SAFE_INTEGER
      )
    case 'decimal':
    case 'money':
      return typeof value === 'string' && DECIMAL.test(value)
    case 'date':
      return typeof value === 'string' && isDate(value)
    case 'datetime':
      return typeof value === 'string' && isDateTime(value)
    case 'select':
      return isOptionValue(field, value)
    case 'multiSelect':
      return (
        Array.isArray(value) &&
        value.every((item) => isOptionValue(field, item)) &&
        new Set(value).size === value.length
      )
    case 'switch':
      return typeof value === 'boolean'
    case 'reference':
      return typeof value === 'string' && UUID.test(value)
    case 'multiReference':
      return (
        Array.isArray(value) &&
        value.every((item) => typeof item === 'string' && UUID.test(item)) &&
        new Set(value).size === value.length
      )
    case 'attachment':
    case 'image':
      return (
        Array.isArray(value) && value.every((item) => typeof item === 'string' && UUID.test(item))
      )
    default:
      return false
  }
}

/** 是否为合法的 ISO 8601 带偏移的日期时间（契约 §3.1） */
export function isDateTime(value: string): boolean {
  return DATETIME.test(value) && isDate(value.slice(0, 10)) && !Number.isNaN(Date.parse(value))
}

/** 是否为 UUID */
export function isUuid(value: string): boolean {
  return UUID.test(value)
}

function isOptionValue(field: FieldBase, value: JsonValue): boolean {
  return typeof value === 'string' && (field.options ?? []).some((option) => option.value === value)
}

/** 是否为合法日期 `YYYY-MM-DD`（契约 §3.1） */
export function isDate(value: string): boolean {
  if (!DATE.test(value)) {
    return false
  }
  const [year, month, day] = value.split('-').map(Number) as [number, number, number]
  const date = new Date(Date.UTC(year, month - 1, day))
  return (
    date.getUTCFullYear() === year && date.getUTCMonth() === month - 1 && date.getUTCDate() === day
  )
}

function checkPresence(
  problems: string[],
  path: string,
  name: string,
  present: boolean,
  expected: boolean,
  type: FieldType,
): void {
  if (expected && !present) {
    problems.push(`${path}.${name}: required for type '${type}'`)
  } else if (!expected && present) {
    problems.push(`${path}.${name}: not allowed for type '${type}'`)
  }
}

function checkText(
  problems: string[],
  path: string,
  key: string | null | undefined,
  text: string | null | undefined,
  name: string,
): void {
  if (!key?.trim() && !text?.trim()) {
    problems.push(`${path}: ${name}Key or ${name} is required`)
  }

  if (key?.trim() && !RESOURCE_KEY.test(key)) {
    problems.push(`${path}.${name}Key: '${key}' is not a valid resource key`)
  }
}

function checkCode(problems: string[], path: string, value: string, pattern: RegExp): void {
  if (!pattern.test(value)) {
    problems.push(`${path}: '${value}' is invalid`)
  }
}

function checkColumns(problems: string[], path: string, columns: number): void {
  if (columns < 1 || columns > 4) {
    problems.push(`${path}: must be within 1..4`)
  }
}

/** 选择器子表（契约 §4.4，1.2）：pickerColumn 只用于 picker，必填且指向本子表的引用列，子表只能有这一列 */
function checkPicker(problems: string[], path: string, detail: FormDetail): void {
  if (detail.layout !== 'picker') {
    if (detail.pickerColumn != null) {
      problems.push(`${path}: pickerColumn is only allowed with layout 'picker'`)
    }
    return
  }
  if (detail.pickerColumn == null) {
    problems.push(`${path}: layout 'picker' requires pickerColumn`)
    return
  }
  const column = detail.fields.find((field) => field.key === detail.pickerColumn)
  if (!column) {
    problems.push(`${path}: pickerColumn '${detail.pickerColumn}' is not a column of this detail`)
  } else if (column.type !== 'reference') {
    problems.push(`${path}: pickerColumn '${detail.pickerColumn}' must be a reference column`)
  }
  if (detail.fields.length !== 1) {
    problems.push(`${path}: a picker detail must have exactly one column (the pickerColumn)`)
  }
}
