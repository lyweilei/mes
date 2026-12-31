/**
 * 字段的显示文本（契约 §3.3）：文本（租户录入、改名覆盖值）优先，否则取资源键。
 * 只读展示的格式化也在这里，渲染组件与测试共用。
 */
import type { FieldBase, FieldOption, FormGroup, JsonValue } from '@mes/shared'

/** 取资源文案的函数（vue-i18n 的 t） */
export type Translate = (key: string) => string

/** 无值时的占位 */
export const EMPTY_TEXT = '-'

function textOrKey(t: Translate, text?: string | null, key?: string | null): string {
  if (text) {
    return text
  }
  return key ? t(key) : ''
}

export const fieldLabel = (t: Translate, field: FieldBase): string =>
  textOrKey(t, field.label, field.labelKey)

export const fieldHelp = (t: Translate, field: FieldBase): string =>
  textOrKey(t, field.help, field.helpKey)

export const groupTitle = (t: Translate, group: FormGroup): string =>
  textOrKey(t, group.title, group.titleKey)

export const optionLabel = (t: Translate, option: FieldOption): string =>
  textOrKey(t, option.label, option.labelKey)

/** 选项值的显示文本；不在选项中的值原样显示（如已删除的旧选项） */
export function optionText(t: Translate, field: FieldBase, value: JsonValue): string {
  const option = (field.options ?? []).find((item) => item.value === value)
  return option ? optionLabel(t, option) : String(value)
}

export interface FormatContext {
  t: Translate
  /** 当前语言，如 zh-CN */
  locale: string
  /** reference / attachment 的显示文本（契约 §6.1 display） */
  display?: Record<string, string | string[]> | null
}

/**
 * 只读展示的文本。多选、附件返回数组（逐项显示），其余返回字符串。
 * 日期时间按浏览器时区显示；按租户时区格式化随 packages/shared 的格式化函数补齐（07 §7）。
 */
export function formatFieldValue(
  field: FieldBase,
  value: JsonValue | undefined,
  context: FormatContext,
): string | string[] {
  const { t, locale, display } = context
  const type = field.type === 'formula' && field.formula ? field.formula.resultType : field.type
  const shown = display?.[field.key]

  if (type === 'reference' && typeof shown === 'string') {
    return shown
  }
  if (type === 'multiReference') {
    return Array.isArray(shown) ? shown : []
  }
  if (type === 'attachment' || type === 'image') {
    return Array.isArray(shown) ? shown : []
  }
  if (value === undefined || value === null || value === '') {
    return EMPTY_TEXT
  }

  switch (type) {
    case 'select':
      return optionText(t, field, value)
    case 'multiSelect':
      return Array.isArray(value) ? value.map((item) => optionText(t, field, item)) : []
    case 'switch':
      return t(value === true ? 'common.value.yes' : 'common.value.no')
    case 'datetime': {
      const date = new Date(String(value))
      return Number.isNaN(date.getTime())
        ? String(value)
        : new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: 'short' }).format(date)
    }
    default:
      return typeof value === 'object' ? JSON.stringify(value) : String(value)
  }
}

/** 渲染器能编辑的类型（FE-005 MVP）；引用类型按只读展示；附件由 AttachmentUploader 渲染（FE-107） */
const EDITABLE_TYPES = new Set([
  'text',
  'textarea',
  'integer',
  'decimal',
  'money',
  'date',
  'datetime',
  'select',
  'multiSelect',
  'switch',
])

export const isEditableType = (type: string): boolean => EDITABLE_TYPES.has(type)

/** 契约中已知的字段类型；不认识的类型（新的次版本）按只读文本展示并告警（契约 §2） */
const KNOWN_TYPES = new Set([
  ...EDITABLE_TYPES,
  'reference',
  'multiReference',
  'attachment',
  'image',
  'formula',
])

export const isKnownType = (type: string): boolean => KNOWN_TYPES.has(type)
