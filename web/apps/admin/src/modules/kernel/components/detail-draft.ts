/**
 * 表单设计里明细子表列的编辑草稿（FE-108 子表列，ADR 0057 #5/#6、ADR 0058 #2/#3）：
 * 后端 `FormLayoutDetail` ↔ 页面状态 ↔ 保存请求，加列的上下移动与提交前校验。
 * 子表本身由业务模块声明（键、行对象、列清单来自表单 Schema 的 `details`），设计只管列怎么摆：
 * 顺序、隐藏、只读、列宽、新行默认值。错误路径同后端 `details[0].columns[1].width`。
 */
import type {
  FieldDefinitionDto,
  FormDetail,
  FormLayoutDetail,
  FormLayoutDetailColumn,
  JsonElement,
} from '@mes/api-client'
import type { FieldError } from '@mes/shared'

import type { DefaultValue } from './form-draft'

export const MIN_COLUMN_WIDTH = 1
const DECIMAL_PATTERN = /^-?\d+(\.\d+)?$/
/** 列宽输入的上限提示（后端只要求 ≥ 1，这里防止误输入过大值） */
export const MAX_COLUMN_WIDTH_HINT = 2000
export const MAX_DETAILS = 10
export const MAX_COLUMNS_PER_DETAIL = 100

export interface DetailColumnDraft {
  key: string
  hidden: boolean
  readonly: boolean
  /** 列宽（像素）；`null` 为默认 */
  width: number | null
  /** 新增行时填入的默认值；`null` 为没有 */
  defaultValue: DefaultValue | null
}

/** 业务模块声明的一张子表（来自表单 Schema），设计页据此列出可设计的子表与列 */
export interface DetailDeclared {
  key: string
  objectCode: string
  titleKey: string | null
  title: string | null
  /** 声明的列键，按声明顺序 */
  columnKeys: string[]
  /** 选择器子表（`layout = picker`）的选择列键；其余子表为 `null` */
  pickerColumn: string | null
}

/** 未声明的已保存列及其在已保存设计里的位置（保存时放回原位） */
export interface PreservedColumn {
  at: number
  column: Readonly<Record<string, unknown>>
}

export interface DetailDraft {
  key: string
  columns: DetailColumnDraft[]
  /**
   * 已保存、但当前声明里没有的列（被当前用户的字段权限过滤，或列已不存在）：设计页不显示，
   * 保存时原样带回，避免别的用户的设置被悄悄删掉（渲染时对不存在的列本就忽略，ADR 0058 #2）
   */
  preserved?: PreservedColumn[]
  // 用宽松类型：`FormLayoutDetailColumn` 含递归的 JsonElement，放进 ref 会触发 TS2589
  /** 选择器子表的选择列：该列隐藏或只读时整张子表不随表单提交，不需要默认值（`isSubmittable`） */
  pickerColumn?: string | null
  /** 整张子表在当前声明里没有（同上原因）：设计页不显示，原样带回 */
  undeclared?: boolean
}

export const detailColumn = (key: string): DetailColumnDraft => ({
  key,
  hidden: false,
  readonly: false,
  width: null,
  defaultValue: null,
})

export function declaredFromSchema(
  details: readonly FormDetail[] | null | undefined,
): DetailDeclared[] {
  return (details ?? []).map((detail) => ({
    key: detail.key,
    objectCode: detail.objectCode,
    titleKey: detail.titleKey ?? null,
    title: detail.title ?? null,
    columnKeys: detail.fields.map((field) => field.key),
    // 生成客户端把 `layout` 误生成为宽松对象类型（NSwag），按值比较，口径同 `isPickerDetail`
    pickerColumn: (detail.layout as unknown) === 'picker' ? (detail.pickerColumn ?? null) : null,
  }))
}

/**
 * 把已保存的设计与声明合并：每个声明的子表都有草稿；已设计的列在前（保持顺序），
 * 之后新增的列按声明顺序追加（与渲染规则一致，ADR 0058 #2）；
 * 声明里没有的列与子表不显示，但保留并在保存时带回（ADR 0089 #6）。
 */
export function mergeDetails(
  saved: readonly FormLayoutDetail[] | null | undefined,
  declared: readonly DetailDeclared[],
): DetailDraft[] {
  const savedByKey = new Map((saved ?? []).map((detail) => [detail.key, detail]))
  const merged = declared.map((detail) => {
    const known = new Set(detail.columnKeys)
    const placed = new Map<string, DetailColumnDraft>()
    const preserved: PreservedColumn[] = []
    const savedColumns = savedByKey.get(detail.key)?.columns ?? []
    savedColumns.forEach((column, at) => {
      if (!known.has(column.key)) {
        preserved.push({ at, column: { ...column } })
      } else if (!placed.has(column.key)) {
        placed.set(column.key, {
          key: column.key,
          hidden: column.hidden ?? false,
          readonly: column.readonly ?? false,
          width: column.width ?? null,
          defaultValue: (column.defaultValue ?? null) as DefaultValue | null,
        })
      }
    })
    for (const key of detail.columnKeys) {
      if (!placed.has(key)) {
        placed.set(key, detailColumn(key))
      }
    }
    return {
      key: detail.key,
      columns: [...placed.values()],
      ...(detail.pickerColumn ? { pickerColumn: detail.pickerColumn } : {}),
      ...(preserved.length > 0 ? { preserved } : {}),
    }
  })
  const declaredKeys = new Set(declared.map((detail) => detail.key))
  const undeclared = (saved ?? [])
    .filter((detail) => !declaredKeys.has(detail.key))
    .map((detail) => ({
      key: detail.key,
      undeclared: true,
      columns: detail.columns.map((column) => ({
        key: column.key,
        hidden: column.hidden ?? false,
        readonly: column.readonly ?? false,
        width: column.width ?? null,
        defaultValue: (column.defaultValue ?? null) as DefaultValue | null,
      })),
    }))
  return [...merged, ...undeclared]
}

/** 只提交有意义的列属性：false / null 省略 */
export function detailsToRequest(details: readonly DetailDraft[]): FormLayoutDetail[] {
  return details.map((detail) => {
    const columns = detail.columns.map((column): FormLayoutDetailColumn => ({
      key: column.key,
      ...(column.hidden ? { hidden: true } : {}),
      ...(column.readonly ? { readonly: true } : {}),
      ...(column.width !== null ? { width: column.width } : {}),
      ...(column.defaultValue !== null ? { defaultValue: column.defaultValue as JsonElement } : {}),
    }))
    // 未声明的列放回它们在已保存设计里的位置，别的用户看到的顺序不变
    const preserved = [...(detail.preserved ?? [])].sort((a, b) => a.at - b.at)
    for (const item of preserved) {
      columns.splice(
        Math.min(item.at, columns.length),
        0,
        item.column as unknown as FormLayoutDetailColumn,
      )
    }
    return { key: detail.key, columns }
  })
}

export function moveDetailColumn(detail: DetailDraft, index: number, delta: -1 | 1): void {
  const to = index + delta
  if (to < 0 || to >= detail.columns.length) {
    return
  }
  const item = detail.columns[index]!
  detail.columns[index] = detail.columns[to]!
  detail.columns[to] = item
}

const error = (field: string, messageKey: string, args?: Record<string, number>): FieldError => ({
  field,
  code: messageKey,
  messageKey,
  ...(args ? { args } : {}),
})

/**
 * 提交前校验：列宽 ≥ 1、数量上限；隐藏的必填列须有默认值，否则新增行填不了、保存必败
 * （同表头规则，ADR 0043 #3；`columnFields` 为各子表行对象的字段清单，按子表键索引）。
 */
export function validateDetails(
  details: readonly DetailDraft[],
  columnFields: ReadonlyMap<string, readonly FieldDefinitionDto[]>,
): FieldError[] {
  const errors: FieldError[] = []
  if (details.length > MAX_DETAILS) {
    errors.push(error('details', 'validation.max', { max: MAX_DETAILS }))
    return errors
  }
  details.forEach((detail, index) => {
    const path = `details[${index}]`
    if (detail.columns.length > MAX_COLUMNS_PER_DETAIL) {
      errors.push(error(`${path}.columns`, 'validation.max', { max: MAX_COLUMNS_PER_DETAIL }))
      return
    }
    const byKey = new Map((columnFields.get(detail.key) ?? []).map((field) => [field.key, field]))
    detail.columns.forEach((column, position) => {
      const columnPath = `${path}.columns[${position}]`
      if (column.width !== null && !Number.isInteger(column.width)) {
        errors.push(error(`${columnPath}.width`, 'validation.integer'))
      } else if (column.width !== null && column.width < MIN_COLUMN_WIDTH) {
        errors.push(error(`${columnPath}.width`, 'validation.min', { min: MIN_COLUMN_WIDTH }))
      }
      const field = byKey.get(column.key)
      // 隐藏、或只读（子表列的只读在新建时同样生效）的必填列，新增行没有默认值就填不了、保存必败
      if (
        field?.required &&
        field.type !== 'formula' &&
        column.key !== detail.pickerColumn &&
        (column.hidden || column.readonly) &&
        column.defaultValue === null
      ) {
        errors.push(error(`${columnPath}.defaultValue`, 'validation.required'))
      }
      // 默认值按列类型自检：后端暂不校验子表默认值（ADR 0058 #3），小数必须是数值串
      if (
        field?.type === 'decimal' &&
        typeof column.defaultValue === 'string' &&
        !DECIMAL_PATTERN.test(column.defaultValue.trim())
      ) {
        errors.push(error(`${columnPath}.defaultValue`, 'validation.pattern'))
      }
    })
  })
  return errors
}
