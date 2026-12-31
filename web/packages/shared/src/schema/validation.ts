/**
 * 表单值校验（契约 §4.3）。判定方法是前后端共同的定义，用例在 docs/contracts/samples/validation-cases.json，
 * 后端（BE-009）用同一批用例测试，保证「页面校验与保存时的服务端校验结果一致」（PRD F-K02）。
 *
 * 每个字段只报第一条错误，检查顺序：必填 → 值的类型（integer / decimal / date / 选项 / 引用）→ 小数位数 →
 * 最少 / 最多字数 → 最小 / 最大值 → 正则。只有「有值」时才检查类型与规则。
 * 计算字段永远只读、不提交，不校验。引用记录是否存在、编码唯一等只有服务端能判定的规则不在这里。
 */
import { compareDecimal, isDate, isDateTime, isUuid } from './checker'
import type { FieldError, FormFieldSchema, FormSchema, JsonValue } from './types'
import { getFieldValue } from './values'

const MAX_SAFE_INTEGER = 9007199254740991
/** 小数的形状：整数部分至多 12 位；小数位数另按 scale 判定（numeric(18,6)） */
const DECIMAL_SHAPE = /^-?\d{1,12}(\.\d+)?$/
const MAX_SCALE = 6
const BLANK = /^\s*$/

type Args = Record<string, JsonValue>

function fail(field: string, code: string, args?: Args): FieldError {
  return args ? { field, code, messageKey: code, args } : { field, code, messageKey: code }
}

/** 「未填」：null、缺省、空字符串、只含空白的字符串、空数组（契约 §4.3） */
export function isEmptyValue(value: JsonValue | undefined): boolean {
  if (value === undefined || value === null) {
    return true
  }
  if (typeof value === 'string') {
    return BLANK.test(value)
  }
  return Array.isArray(value) && value.length === 0
}

/** Unicode 码点数（契约 §4.3：生僻字、表情各算一个字） */
export function codePointLength(value: string): number {
  return [...value].length
}

const patternCache = new Map<string, RegExp | null>()

/** 整串匹配的正则（ECMAScript 语法、不加 u 标志）；语法错误返回 null（由 Schema 检查器报告） */
function compilePattern(pattern: string): RegExp | null {
  let compiled = patternCache.get(pattern)
  if (compiled === undefined) {
    try {
      compiled = new RegExp(`^(?:${pattern})$`)
    } catch {
      compiled = null
    }
    patternCache.set(pattern, compiled)
  }
  return compiled
}

export interface ValidateOptions {
  /**
   * 字段修改前的值（编辑时为记录原值；新建时省略）。
   * 已停用的选项只允许保留原值，新录入或变更为停用选项时报错（契约 §4.3）。
   */
  original?: JsonValue | undefined
}

/** 校验一个字段的值，通过返回 null */
export function validateField(
  field: FormFieldSchema,
  value: JsonValue | undefined,
  options: ValidateOptions = {},
): FieldError | null {
  if (field.type === 'formula') {
    return null
  }
  if (isEmptyValue(value)) {
    return field.required ? fail(field.key, 'validation.required') : null
  }
  const present = value as JsonValue
  return checkType(field, present, options.original) ?? checkRules(field, present)
}

/**
 * 校验整张表单（计算字段除外），返回全部字段错误。
 * `original` 为记录修改前的值（编辑时传入记录的 values），用于判定停用选项。
 */
export function validateFormValues(
  schema: FormSchema,
  values: Record<string, JsonValue>,
  original?: Record<string, JsonValue>,
): FieldError[] {
  const errors: FieldError[] = []
  for (const field of schema.fields) {
    const error = validateField(field, getFieldValue(values, field.key), {
      original: original ? getFieldValue(original, field.key) : undefined,
    })
    if (error) {
      errors.push(error)
    }
  }
  return errors
}

function checkType(
  field: FormFieldSchema,
  value: JsonValue,
  original: JsonValue | undefined,
): FieldError | null {
  const key = field.key
  switch (field.type) {
    case 'integer':
      return typeof value === 'number' &&
        Number.isInteger(value) &&
        Math.abs(value) <= MAX_SAFE_INTEGER
        ? null
        : fail(key, 'validation.integer')
    case 'decimal':
    case 'money': {
      if (typeof value !== 'string' || !DECIMAL_SHAPE.test(value)) {
        return fail(key, 'validation.decimal')
      }
      const scale = field.scale ?? MAX_SCALE
      const fraction = value.split('.')[1] ?? ''
      return fraction.length > scale ? fail(key, 'validation.decimal_scale', { scale }) : null
    }
    case 'date':
      return typeof value === 'string' && isDate(value) ? null : fail(key, 'validation.date')
    case 'datetime':
      return typeof value === 'string' && isDateTime(value) ? null : fail(key, 'validation.date')
    case 'select':
      return isSelectable(field, value, original) ? null : fail(key, 'validation.option_invalid')
    case 'multiSelect': {
      const kept = Array.isArray(original) ? original : []
      const valid =
        Array.isArray(value) &&
        new Set(value).size === value.length &&
        value.every((item) => isSelectable(field, item, kept.includes(item) ? item : undefined))
      return valid ? null : fail(key, 'validation.option_invalid')
    }
    case 'multiReference':
      return Array.isArray(value) &&
        new Set(value).size === value.length &&
        value.every((item) => typeof item === 'string' && isUuid(item))
        ? null
        : fail(key, 'validation.reference_invalid')
    case 'reference':
      return typeof value === 'string' && isUuid(value)
        ? null
        : fail(key, 'validation.reference_invalid')
    default:
      return null
  }
}

/** 选项存在；停用的选项只能是原值 */
function isSelectable(
  field: FormFieldSchema,
  value: JsonValue,
  original: JsonValue | undefined,
): boolean {
  const option = (field.options ?? []).find((item) => item.value === value)
  return option !== undefined && (!option.disabled || value === original)
}

function checkRules(field: FormFieldSchema, value: JsonValue): FieldError | null {
  const rules = field.rules
  if (!rules) {
    return null
  }
  const key = field.key

  if (typeof value === 'string' && (field.type === 'text' || field.type === 'textarea')) {
    const length = codePointLength(value)
    if (rules.minLength != null && length < rules.minLength) {
      return fail(key, 'validation.min_length', { min: rules.minLength })
    }
    if (rules.maxLength != null && length > rules.maxLength) {
      return fail(key, 'validation.max_length', { max: rules.maxLength })
    }
  }

  if (field.type === 'integer' || field.type === 'decimal' || field.type === 'money') {
    const decimal = typeof value === 'number' ? String(value) : (value as string)
    if (rules.min != null && compareDecimal(decimal, rules.min) < 0) {
      return fail(key, 'validation.min', { min: rules.min })
    }
    if (rules.max != null && compareDecimal(decimal, rules.max) > 0) {
      return fail(key, 'validation.max', { max: rules.max })
    }
  }

  if (field.type === 'text' && typeof value === 'string' && rules.pattern != null) {
    const pattern = compilePattern(rules.pattern)
    if (pattern && !pattern.test(value)) {
      return fail(key, 'validation.pattern')
    }
  }
  return null
}
