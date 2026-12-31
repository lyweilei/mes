/**
 * 字段管理（FE-008）的编辑草稿：字段定义（BE-008）↔ 对话框里的可编辑状态 ↔ 新增 / 修改请求，
 * 以及提交前的前端校验。规则与后端 `CustomFieldValidator` 一致（ADR 0009 #10），后端仍会再校验一次，
 * 错误路径相同（`code`、`options[2].value`、`rules.min`…），两边的错误都按路径显示在对应输入项上。
 */
import type {
  AttachmentOptions,
  CreateCustomFieldRequest,
  FieldDefinitionDto,
  FieldOption,
  FieldRules,
  FieldType,
  UpdateCustomFieldRequest,
} from '@mes/api-client'
import { codePointLength, compareDecimal, type FieldError, type JsonValue } from '@mes/shared'

/** 自定义字段可选的类型（ADR 0009 #9、ADR 0034）；公式随 BE-202 开放 */
export const CUSTOM_FIELD_TYPES = [
  'text',
  'textarea',
  'integer',
  'decimal',
  'date',
  'datetime',
  'select',
  'multiSelect',
  'switch',
  'reference',
  'attachment',
  'money',
  'image',
] as const satisfies readonly FieldType[]

export type CustomFieldType = (typeof CUSTOM_FIELD_TYPES)[number]

/** 自定义字段键的前缀（契约 §3.2） */
const CUSTOM_KEY_PREFIX = 'ext.'

export const MAX_NAME_LENGTH = 50
export const MAX_HELP_LENGTH = 200
export const MAX_SCALE = 6
export const MAX_TEXT_LENGTH = 10000
export const MAX_ATTACHMENT_COUNT = 20
export const MAX_ATTACHMENT_SIZE_MB = 200
export const MAX_ACCEPT_COUNT = 50

const CODE_PATTERN = /^[a-z][a-z0-9_]{0,39}$/
const OPTION_VALUE_PATTERN = /^[a-z0-9][a-z0-9_]{0,39}$/
const INTEGER_PATTERN = /^-?\d{1,16}$/
const DECIMAL_PATTERN = /^-?\d{1,12}(\.\d{1,6})?$/
const ACCEPT_PATTERN = /^\.[a-z0-9]{1,10}$/
const MAX_SAFE_INTEGER = 9007199254740991n

export const hasOptions = (type: FieldType): boolean => type === 'select' || type === 'multiSelect'
export const hasLength = (type: FieldType): boolean => type === 'text' || type === 'textarea'
export const hasRange = (type: FieldType): boolean =>
  type === 'integer' || type === 'decimal' || type === 'money'
export const hasPattern = (type: FieldType): boolean => type === 'text'
export const hasReference = (type: FieldType): boolean => type === 'reference'
export const hasAttachment = (type: FieldType): boolean => type === 'attachment' || type === 'image'

/** 允许的扩展名输入：逗号 / 空白分隔，统一小写；空串即不收窄 */
export const parseAccept = (text: string): string[] =>
  text
    .split(/[\s,，;；]+/)
    .map((item) => item.trim().toLowerCase())
    .filter((item) => item !== '')

/** 自定义字段的编码：键去掉 `ext.` 前缀 */
export const customFieldCode = (key: string): string =>
  key.startsWith(CUSTOM_KEY_PREFIX) ? key.slice(CUSTOM_KEY_PREFIX.length) : key

export interface OptionDraft {
  value: string
  label: string
  disabled: boolean
  /** 已保存过的选项：值不可改、不能删除，只能停用（ADR 0009 #7） */
  saved: boolean
}

export interface FieldDraft {
  /** 编码；修改时只读 */
  code: string
  type: FieldType
  name: string
  help: string
  required: boolean
  filterable: boolean
  listVisible: boolean
  exportable: boolean
  options: OptionDraft[]
  /** 引用的业务对象（仅引用类型）；创建后不可改 */
  referenceObject: string
  /** 附件配置（仅附件类型）：只能在附件对象配置内收窄，留空取对象默认 */
  attachmentMaxCount: number | null
  attachmentMaxSizeMb: number | null
  /** 允许的扩展名，逗号分隔，如 `.pdf, .png` */
  attachmentAccept: string
  scale: number | null
  minLength: number | null
  maxLength: number | null
  min: string
  max: string
  pattern: string
  /** 修改时原样带回（乐观并发，ADR 0009 #12） */
  version: number | null
}

/** 新增字段的初始草稿：默认可在列表显示、可导出（与后端缺省一致） */
export function emptyDraft(): FieldDraft {
  return {
    code: '',
    type: 'text',
    name: '',
    help: '',
    required: false,
    filterable: false,
    listVisible: true,
    exportable: true,
    options: [],
    referenceObject: '',
    attachmentMaxCount: null,
    attachmentMaxSizeMb: null,
    attachmentAccept: '',
    scale: null,
    minLength: null,
    maxLength: null,
    min: '',
    max: '',
    pattern: '',
    version: null,
  }
}

export function draftFromField(field: FieldDefinitionDto): FieldDraft {
  const rules = field.rules ?? {}
  return {
    code: customFieldCode(field.key),
    type: field.type,
    name: field.label ?? '',
    help: field.help ?? '',
    required: field.required ?? false,
    filterable: field.filterable ?? false,
    listVisible: field.listVisible ?? false,
    exportable: field.exportable ?? false,
    options: (field.options ?? []).map((option) => ({
      value: option.value,
      label: option.label ?? '',
      disabled: option.disabled ?? false,
      saved: true,
    })),
    referenceObject: field.reference?.objectCode ?? '',
    attachmentMaxCount: field.attachment?.maxCount ?? null,
    attachmentMaxSizeMb: field.attachment?.maxSizeMb ?? null,
    attachmentAccept: (field.attachment?.accept ?? []).join(', '),
    scale: field.scale ?? null,
    minLength: rules.minLength ?? null,
    maxLength: rules.maxLength ?? null,
    min: rules.min ?? '',
    max: rules.max ?? '',
    pattern: rules.pattern ?? '',
    version: field.version ?? null,
  }
}

/** 空白文本按未填写处理：可选属性省略，不提交空串 */
const textOrNull = (value: string): string | null => (value.trim() === '' ? null : value.trim())

function toOptions(draft: FieldDraft): FieldOption[] | null {
  if (!hasOptions(draft.type)) {
    return null
  }
  return draft.options.map((option) => ({
    value: option.value.trim(),
    label: option.label.trim(),
    ...(option.disabled ? { disabled: true } : {}),
  }))
}

/** 只给出适用于该类型的规则；一条都没有时省略（后端对不适用的规则返回 400） */
function toRules(draft: FieldDraft): FieldRules | null {
  const rules: FieldRules = {}
  if (hasLength(draft.type)) {
    if (draft.minLength !== null) rules.minLength = draft.minLength
    if (draft.maxLength !== null) rules.maxLength = draft.maxLength
  }
  if (hasRange(draft.type)) {
    const min = textOrNull(draft.min)
    const max = textOrNull(draft.max)
    if (min !== null) rules.min = min
    if (max !== null) rules.max = max
  }
  if (hasPattern(draft.type) && draft.pattern !== '') {
    rules.pattern = draft.pattern
  }
  return Object.keys(rules).length > 0 ? rules : null
}

/** 只给出附件类型的配置；三项都没填时省略 */
function toAttachment(draft: FieldDraft): AttachmentOptions | null {
  if (!hasAttachment(draft.type)) {
    return null
  }
  const accept = parseAccept(draft.attachmentAccept)
  const options: AttachmentOptions = {}
  if (draft.attachmentMaxCount !== null) options.maxCount = draft.attachmentMaxCount
  if (draft.attachmentMaxSizeMb !== null) options.maxSizeMb = draft.attachmentMaxSizeMb
  if (accept.length > 0) options.accept = accept
  return Object.keys(options).length > 0 ? options : null
}

function toSpec(draft: FieldDraft) {
  return {
    name: draft.name.trim(),
    help: textOrNull(draft.help),
    required: draft.required,
    filterable: draft.filterable,
    listVisible: draft.listVisible,
    exportable: draft.exportable,
    options: toOptions(draft),
    scale: draft.type === 'decimal' || draft.type === 'money' ? draft.scale : null,
    rules: toRules(draft),
    attachment: toAttachment(draft),
  }
}

export function toCreateRequest(draft: FieldDraft): CreateCustomFieldRequest {
  return {
    code: draft.code.trim(),
    type: draft.type,
    ...(hasReference(draft.type) ? { referenceObject: draft.referenceObject } : {}),
    ...toSpec(draft),
  }
}

/** 修改是整体替换可变属性（BE-008 `UpdateCustomFieldRequest`）；类型照原样带回 */
export function toUpdateRequest(draft: FieldDraft): UpdateCustomFieldRequest {
  return { version: draft.version, type: draft.type, ...toSpec(draft) }
}

function error(field: string, messageKey: string, args?: Record<string, JsonValue>): FieldError {
  return { field, code: messageKey, messageKey, ...(args ? { args } : {}) }
}

function checkText(
  errors: FieldError[],
  field: string,
  value: string,
  required: boolean,
  max: number,
): void {
  if (value.trim() === '') {
    if (required) errors.push(error(field, 'validation.required'))
    return
  }
  if (codePointLength(value.trim()) > max) {
    errors.push(error(field, 'validation.max_length', { max }))
  }
}

function checkOptions(errors: FieldError[], draft: FieldDraft): void {
  if (!hasOptions(draft.type)) {
    return
  }
  if (draft.options.length === 0) {
    errors.push(error('options', 'validation.required'))
    return
  }
  const seen = new Set<string>()
  draft.options.forEach((option, index) => {
    const path = `options[${index}]`
    const value = option.value.trim()
    if (!OPTION_VALUE_PATTERN.test(value)) {
      errors.push(error(`${path}.value`, 'validation.pattern'))
    } else if (seen.has(value)) {
      errors.push(error(`${path}.value`, 'error.common.code.duplicated', { code: value }))
    }
    seen.add(value)
    checkText(errors, `${path}.label`, option.label, true, MAX_NAME_LENGTH)
  })
}

function decimalPlaces(value: string): number {
  const point = value.indexOf('.')
  return point < 0 ? 0 : value.length - point - 1
}

/** 范围边界：整数字段必须是安全整数，小数字段符合 numeric(18,6) 与小数位数（契约 §4.3） */
function checkBound(
  errors: FieldError[],
  field: string,
  value: string,
  draft: FieldDraft,
): boolean {
  if (draft.type === 'integer') {
    if (
      !INTEGER_PATTERN.test(value) ||
      BigInt(value) > MAX_SAFE_INTEGER ||
      BigInt(value) < -MAX_SAFE_INTEGER
    ) {
      errors.push(error(field, 'validation.integer'))
      return false
    }
    return true
  }
  if (!DECIMAL_PATTERN.test(value)) {
    errors.push(error(field, 'validation.decimal'))
    return false
  }
  const scale = draft.scale ?? MAX_SCALE
  if (decimalPlaces(value) > scale) {
    errors.push(error(field, 'validation.decimal_scale', { scale }))
    return false
  }
  return true
}

function isValidPattern(pattern: string): boolean {
  try {
    new RegExp(`^(?:${pattern})$`)
    return true
  } catch {
    return false
  }
}

function checkRules(errors: FieldError[], draft: FieldDraft): void {
  if (hasLength(draft.type)) {
    for (const [field, value] of [
      ['rules.minLength', draft.minLength],
      ['rules.maxLength', draft.maxLength],
    ] as const) {
      if (value !== null && value > MAX_TEXT_LENGTH) {
        errors.push(error(field, 'validation.max', { max: String(MAX_TEXT_LENGTH) }))
      }
    }
    if (draft.minLength !== null && draft.maxLength !== null && draft.minLength > draft.maxLength) {
      errors.push(error('rules.minLength', 'validation.max', { max: String(draft.maxLength) }))
    }
  }
  if (hasRange(draft.type)) {
    const min = textOrNull(draft.min)
    const max = textOrNull(draft.max)
    const minValid = min !== null && checkBound(errors, 'rules.min', min, draft)
    const maxValid = max !== null && checkBound(errors, 'rules.max', max, draft)
    if (minValid && maxValid && compareDecimal(min, max) > 0) {
      errors.push(error('rules.min', 'validation.max', { max }))
    }
  }
  if (hasPattern(draft.type) && draft.pattern !== '' && !isValidPattern(draft.pattern)) {
    errors.push(error('rules.pattern', 'validation.pattern'))
  }
}

function checkAttachment(errors: FieldError[], draft: FieldDraft): void {
  if (!hasAttachment(draft.type)) {
    return
  }
  const bounds = [
    ['attachment.maxCount', draft.attachmentMaxCount, MAX_ATTACHMENT_COUNT],
    ['attachment.maxSizeMb', draft.attachmentMaxSizeMb, MAX_ATTACHMENT_SIZE_MB],
  ] as const
  for (const [field, value, max] of bounds) {
    if (value === null) continue
    if (value < 1) {
      errors.push(error(field, 'validation.min', { min: '1' }))
    } else if (value > max) {
      errors.push(error(field, 'validation.max', { max: String(max) }))
    }
  }
  const accept = parseAccept(draft.attachmentAccept)
  if (accept.length > MAX_ACCEPT_COUNT) {
    errors.push(error('attachment.accept', 'validation.max', { max: MAX_ACCEPT_COUNT }))
  } else if (accept.some((item) => !ACCEPT_PATTERN.test(item))) {
    errors.push(error('attachment.accept', 'validation.pattern'))
  }
}

/** 提交前校验；`creating` 时另校验编码与类型（修改时两者不可改） */
export function validateDraft(draft: FieldDraft, creating: boolean): FieldError[] {
  const errors: FieldError[] = []
  if (creating) {
    if (draft.code.trim() === '') {
      errors.push(error('code', 'validation.required'))
    } else if (!CODE_PATTERN.test(draft.code.trim())) {
      errors.push(error('code', 'validation.pattern'))
    }
    if (!(CUSTOM_FIELD_TYPES as readonly string[]).includes(draft.type)) {
      errors.push(error('type', 'validation.option_invalid'))
    }
    if (hasReference(draft.type) && draft.referenceObject === '') {
      errors.push(error('referenceObject', 'validation.required'))
    }
  }
  checkText(errors, 'name', draft.name, true, MAX_NAME_LENGTH)
  checkText(errors, 'help', draft.help, false, MAX_HELP_LENGTH)
  checkOptions(errors, draft)
  if (
    (draft.type === 'decimal' || draft.type === 'money') &&
    draft.scale !== null &&
    (draft.scale < 0 || draft.scale > MAX_SCALE)
  ) {
    errors.push(error('scale', 'validation.max', { max: String(MAX_SCALE) }))
  }
  checkRules(errors, draft)
  checkAttachment(errors, draft)
  return errors
}
