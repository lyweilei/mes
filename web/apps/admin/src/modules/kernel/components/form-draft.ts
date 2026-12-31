/**
 * 表单设计（FE-108，F-K02，BE-111）的编辑草稿：后端 `FormDefinitionDto` ↔ 页面上可编辑的状态 ↔ 保存请求，
 * 加上分组 / 字段位置的纯操作（上下移动、跨组、放置 / 取出）与提交前校验。
 * 规则与后端 `FormDefinitionValidator` 一致（ADR 0043 #3、#7），后端仍会再校验一次，错误路径相同
 * （`name`、`columns`、`groups[0].code`、`groups[0].fields[1].span`、`…defaultValue`），两边的错误都按路径显示。
 */
import type {
  FieldDefinitionDto,
  FieldType,
  FormDefinitionDto,
  JsonElement,
  SaveFormDefinitionRequest,
} from '@mes/api-client'
import { codePointLength, type FieldError, type JsonValue } from '@mes/shared'

import { detailsToRequest, type DetailDraft } from './detail-draft'

export const MAX_FORM_NAME_LENGTH = 50
export const MAX_GROUP_TITLE_LENGTH = 50
export const MAX_GROUPS = 20
export const MAX_FIELDS_PER_FORM = 200
export const MAX_ROLES = 50
export const MIN_COLUMNS = 1
export const MAX_COLUMNS = 4
export const DEFAULT_COLUMNS = 2

const GROUP_CODE_PATTERN = /^[a-z][a-z0-9_]{0,29}$/

/** 默认值的取值形态：文本 / 小数串、整数、开关、多选；不用递归的 JSON 类型，避免响应式展开过深 */
export type DefaultValue = string | number | boolean | string[]

/** 字段在表单里的一个位置 */
export interface Placement {
  key: string
  hidden: boolean
  readonly: boolean
  /** 占几列；`null` 为默认（1 列） */
  span: number | null
  /** 新建时的默认值；`null` 为没有 */
  defaultValue: DefaultValue | null
}

export interface GroupDraft {
  code: string
  title: string
  /** 分组列数；`null` 取表单级 */
  columns: number | null
  fields: Placement[]
}

export interface FormDraft {
  name: string
  isDefault: boolean
  roleIds: string[]
  columns: number
  groups: GroupDraft[]
  /** 明细子表的列设计；子表由业务模块声明，加载表单时与声明合并（`mergeDetails`），没有子表的对象为空 */
  details: DetailDraft[]
  /** 修改时原样带回（乐观并发，ADR 0043 #7）；新增为 `null` */
  version: number | null
}

export function placement(key: string): Placement {
  return { key, hidden: false, readonly: false, span: null, defaultValue: null }
}

/** 新增表单的初始草稿：一个分组，放入全部字段（与内置默认表单相同的摆法） */
export function emptyFormDraft(fieldKeys: readonly string[], groupTitle: string): FormDraft {
  return {
    name: '',
    isDefault: false,
    roleIds: [],
    columns: DEFAULT_COLUMNS,
    groups: [{ code: 'basic', title: groupTitle, columns: null, fields: fieldKeys.map(placement) }],
    details: [],
    version: null,
  }
}

export function draftFromDefinition(dto: FormDefinitionDto): FormDraft {
  return {
    name: dto.name,
    isDefault: dto.isDefault,
    roleIds: [...dto.roleIds],
    columns: dto.columns,
    groups: dto.groups.map((group) => ({
      code: group.code,
      title: group.title,
      columns: group.columns ?? null,
      fields: group.fields.map((item) => ({
        key: item.key,
        hidden: item.hidden ?? false,
        readonly: item.readonly ?? false,
        span: item.span ?? null,
        defaultValue: (item.defaultValue ?? null) as DefaultValue | null,
      })),
    })),
    // 子表列设计依赖业务模块的声明，由调用方用 `mergeDetails(dto.details, 声明)` 补上
    details: [],
    version: dto.version,
  }
}

/** 只提交有意义的位置属性：false / null 省略 */
export function toRequest(draft: FormDraft): SaveFormDefinitionRequest {
  return {
    ...(draft.version !== null ? { version: draft.version } : {}),
    name: draft.name.trim(),
    isDefault: draft.isDefault,
    roleIds: draft.roleIds,
    columns: draft.columns,
    groups: draft.groups.map((group) => ({
      code: group.code.trim(),
      title: group.title.trim(),
      ...(group.columns !== null ? { columns: group.columns } : {}),
      fields: group.fields.map((item) => ({
        key: item.key,
        ...(item.hidden ? { hidden: true } : {}),
        ...(item.readonly ? { readonly: true } : {}),
        ...(item.span !== null ? { span: item.span } : {}),
        ...(item.defaultValue !== null ? { defaultValue: item.defaultValue as JsonElement } : {}),
      })),
    })),
    details: detailsToRequest(draft.details),
  }
}

/** 分组的实际列数 */
export const groupColumns = (draft: FormDraft, group: GroupDraft): number =>
  group.columns ?? draft.columns

/** 还没有放进任何分组的字段键，按字段清单顺序 */
export function unplacedKeys(draft: FormDraft, fieldKeys: readonly string[]): string[] {
  const placed = new Set(draft.groups.flatMap((group) => group.fields.map((item) => item.key)))
  return fieldKeys.filter((key) => !placed.has(key))
}

/** 生成表单内不重复的分组代码 `group_N` */
export function nextGroupCode(draft: FormDraft): string {
  const codes = new Set(draft.groups.map((group) => group.code))
  for (let index = draft.groups.length + 1; ; index++) {
    const code = `group_${index}`
    if (!codes.has(code)) {
      return code
    }
  }
}

export function addGroup(draft: FormDraft, title: string): void {
  draft.groups.push({ code: nextGroupCode(draft), title, columns: null, fields: [] })
}

/** 删除分组：组内字段变为「未放置」（渲染时会追加到最后一个分组） */
export function removeGroup(draft: FormDraft, index: number): void {
  draft.groups.splice(index, 1)
}

function swap<T>(list: T[], from: number, to: number): void {
  if (to < 0 || to >= list.length) {
    return
  }
  const item = list[from]!
  list[from] = list[to]!
  list[to] = item
}

export function moveGroup(draft: FormDraft, index: number, delta: -1 | 1): void {
  swap(draft.groups, index, index + delta)
}

export function moveField(group: GroupDraft, index: number, delta: -1 | 1): void {
  swap(group.fields, index, index + delta)
}

/** 把字段放到另一个分组的末尾；跨组后 `span` 超出新分组列数时收敛 */
export function moveFieldToGroup(draft: FormDraft, from: number, index: number, to: number): void {
  const source = draft.groups[from]
  const target = draft.groups[to]
  if (!source || !target || from === to) {
    return
  }
  const [item] = source.fields.splice(index, 1)
  if (!item) {
    return
  }
  const columns = groupColumns(draft, target)
  if (item.span !== null && item.span > columns) {
    item.span = columns
  }
  target.fields.push(item)
}

export function removeField(group: GroupDraft, index: number): void {
  group.fields.splice(index, 1)
}

export function addField(group: GroupDraft, key: string): void {
  group.fields.push(placement(key))
}

/** 修改列数后，超出的跨列数收敛到列数（设计里不会留下后端必拒的 span） */
export function clampSpans(draft: FormDraft): void {
  for (const group of draft.groups) {
    const columns = groupColumns(draft, group)
    for (const item of group.fields) {
      if (item.span !== null && item.span > columns) {
        item.span = columns
      }
    }
  }
}

/** 可以设默认值的字段类型；引用、附件、计算字段、日期时间不设（ADR 0043 #4） */
export type DefaultKind =
  'text' | 'integer' | 'decimal' | 'date' | 'select' | 'multiSelect' | 'switch'

const DEFAULT_KINDS: Partial<Record<FieldType, DefaultKind>> = {
  text: 'text',
  textarea: 'text',
  integer: 'integer',
  decimal: 'decimal',
  money: 'decimal',
  date: 'date',
  select: 'select',
  multiSelect: 'multiSelect',
  switch: 'switch',
}

export const defaultKind = (type: FieldType): DefaultKind | null => DEFAULT_KINDS[type] ?? null

function error(field: string, messageKey: string, args?: Record<string, JsonValue>): FieldError {
  return { field, code: messageKey, messageKey, ...(args ? { args } : {}) }
}

/** 提交前校验（规则与路径同后端 `FormDefinitionValidator`）；字段规则类的默认值错误由后端判定 */
export function validateFormDraft(
  draft: FormDraft,
  fields: readonly FieldDefinitionDto[],
): FieldError[] {
  const errors: FieldError[] = []
  const name = draft.name.trim()
  if (name === '') {
    errors.push(error('name', 'validation.required'))
  } else if (codePointLength(name) > MAX_FORM_NAME_LENGTH) {
    errors.push(error('name', 'validation.max_length', { max: MAX_FORM_NAME_LENGTH }))
  }
  checkColumns(errors, 'columns', draft.columns)
  if (draft.roleIds.length > MAX_ROLES) {
    errors.push(error('roleIds', 'validation.max', { max: MAX_ROLES }))
  }
  if (draft.groups.length === 0) {
    errors.push(error('groups', 'validation.required'))
    return errors
  }
  if (draft.groups.length > MAX_GROUPS) {
    errors.push(error('groups', 'validation.max', { max: MAX_GROUPS }))
    return errors
  }
  const byKey = new Map(fields.map((field) => [field.key, field]))
  const codes = new Set<string>()
  draft.groups.forEach((group, index) => {
    const path = `groups[${index}]`
    const code = group.code.trim()
    if (!GROUP_CODE_PATTERN.test(code)) {
      errors.push(error(`${path}.code`, 'validation.pattern'))
    } else if (codes.has(code)) {
      errors.push(error(`${path}.code`, 'validation.option_invalid'))
    }
    codes.add(code)
    const title = group.title.trim()
    if (title === '') {
      errors.push(error(`${path}.title`, 'validation.required'))
    } else if (codePointLength(title) > MAX_GROUP_TITLE_LENGTH) {
      errors.push(error(`${path}.title`, 'validation.max_length', { max: MAX_GROUP_TITLE_LENGTH }))
    }
    if (group.columns !== null) {
      checkColumns(errors, `${path}.columns`, group.columns)
    }
    if (group.fields.length === 0) {
      errors.push(error(`${path}.fields`, 'validation.required'))
    }
    const columns = groupColumns(draft, group)
    group.fields.forEach((item, position) => {
      const itemPath = `${path}.fields[${position}]`
      if (item.span !== null && (item.span < 1 || item.span > columns)) {
        errors.push(
          item.span < 1
            ? error(`${itemPath}.span`, 'validation.min', { min: 1 })
            : error(`${itemPath}.span`, 'validation.max', { max: columns }),
        )
      }
      // 必填字段隐藏后用户填不了，必须有默认值兜底（ADR 0043 #3）
      if (item.hidden && byKey.get(item.key)?.required && item.defaultValue === null) {
        errors.push(error(`${itemPath}.defaultValue`, 'validation.required'))
      }
    })
  })
  const total = draft.groups.reduce((sum, group) => sum + group.fields.length, 0)
  if (total > MAX_FIELDS_PER_FORM) {
    errors.push(error('groups', 'validation.max', { max: MAX_FIELDS_PER_FORM }))
  }
  return errors
}

function checkColumns(errors: FieldError[], path: string, columns: number): void {
  if (columns < MIN_COLUMNS) {
    errors.push(error(path, 'validation.min', { min: MIN_COLUMNS }))
  } else if (columns > MAX_COLUMNS) {
    errors.push(error(path, 'validation.max', { max: MAX_COLUMNS }))
  }
}
