// 字段选择用的树（FE-322）：把打印字段清单整理成「数据源 → 字段（引用字段下挂被引用对象的字段）」，
// 并按调用处的限制过滤；还提供「内容里的占位符」「字段类型查找」等小工具。
import type { FieldType, PrintFieldDto, PrintFieldsDto } from '@mes/api-client'

import { printFieldName } from './print-fields'

export type Translate = (key: string, values?: Record<string, string | number>) => string

export interface FieldNode {
  /** 树节点唯一标识 */
  id: string
  label: string
  /** 可插入的字段键；分组节点没有 */
  key?: string
  type?: FieldType
  children?: FieldNode[]
}

export interface TreeOptions {
  /** 取哪个数据源的字段：`main`（主表 + 系统变量）或明细表键（只有该明细表的字段） */
  scope: string
  /** 只保留满足条件的字段；省略为全部 */
  accept?: (field: PrintFieldDto) => boolean
  /** 页眉页脚可用「当前页数」「总页数」 */
  allowPage?: boolean
  /** 不要系统变量（明细列里不用） */
  withoutSystem?: boolean
}

const PAGE_VARIABLES = ['sys.page', 'sys.pages'] as const

function toNode(
  t: Translate,
  field: PrintFieldDto,
  accept: (field: PrintFieldDto) => boolean,
  prefix: string,
): FieldNode | null {
  const children = (field.children ?? [])
    .map((child) => toNode(t, child, accept, prefix))
    .filter((node): node is FieldNode => node !== null)
  const own = accept(field)
  if (!own && children.length === 0) {
    return null
  }
  return {
    id: `${prefix}${field.key}`,
    label: printFieldName(t, field),
    key: own ? field.key : undefined,
    type: field.type,
    children: children.length > 0 ? children : undefined,
  }
}

function group(
  t: Translate,
  id: string,
  label: string,
  fields: readonly PrintFieldDto[],
  accept: (field: PrintFieldDto) => boolean,
): FieldNode | null {
  const children = fields
    .map((field) => toNode(t, field, accept, `${id}:`))
    .filter((node): node is FieldNode => node !== null)
  return children.length > 0 ? { id, label, children } : null
}

/** 字段选择树：主表字段、系统变量（含页码）或某个明细表的字段 */
export function buildFieldTree(
  t: Translate,
  fields: PrintFieldsDto,
  options: TreeOptions,
): FieldNode[] {
  const accept = options.accept ?? (() => true)
  const result: Array<FieldNode | null> = []
  if (options.scope === 'main') {
    result.push(group(t, 'main', t('ui.kernel.print_designer.group_main'), fields.fields, accept))
    if (!options.withoutSystem) {
      const system = group(
        t,
        'system',
        t('ui.kernel.print_designer.group_system'),
        fields.systemVariables ?? [],
        accept,
      )
      const pages: FieldNode[] = options.allowPage
        ? PAGE_VARIABLES.map((key) => ({
            id: `page:${key}`,
            key,
            label: t(`ui.kernel.print_designer.var_${key.slice(4)}`),
            type: 'text' as FieldType,
          }))
        : []
      if (system || pages.length > 0) {
        result.push({
          id: 'system',
          label: t('ui.kernel.print_designer.group_system'),
          children: [...(system?.children ?? []), ...pages],
        })
      }
    }
  } else {
    const detail = fields.details.find((item) => item.key === options.scope)
    if (detail) {
      result.push(group(t, `detail:${detail.key}`, detail.key, detail.fields, accept))
    }
  }
  return result.filter((node): node is FieldNode => node !== null)
}

function* walk(list: readonly PrintFieldDto[]): Generator<PrintFieldDto> {
  for (const field of list) {
    yield field
    if (field.children) {
      yield* walk(field.children)
    }
  }
}

/** 找某个字段（主表、明细表、系统变量里按键找） */
export function findField(fields: PrintFieldsDto, key: string): PrintFieldDto | undefined {
  const pools = [
    fields.fields,
    fields.systemVariables ?? [],
    ...fields.details.map((detail) => detail.fields),
  ]
  for (const pool of pools) {
    for (const field of walk(pool)) {
      if (field.key === key) {
        return field
      }
    }
  }
  return undefined
}

const SINGLE_PLACEHOLDER = /^\s*\{\{\s*([^{}]+?)\s*\}\}\s*$/

/** 内容恰好是一个占位符时，返回它引用的字段；混写文字时不算 */
export function singleField(
  fields: PrintFieldsDto,
  content: string | null | undefined,
): PrintFieldDto | undefined {
  const key = content ? SINGLE_PLACEHOLDER.exec(content)?.[1] : undefined
  return key ? findField(fields, key) : undefined
}

/** 内容绑定的是金额类字段才能用「大写」（混写或手输时不可用） */
export const isMoneyContent = (
  fields: PrintFieldsDto,
  content: string | null | undefined,
): boolean => singleField(fields, content)?.type === 'money'

/** 图片字段：图片类型；多图模式下附件类型也可以（附件里的 PDF 先转成图片） */
export const imageFieldAccept =
  (multiImage: boolean) =>
  (field: PrintFieldDto): boolean =>
    field.type === 'image' || (multiImage && field.type === 'attachment')

/** 在光标处插入占位符；没有光标信息时追加到末尾。返回新内容与光标位置 */
export function insertPlaceholder(
  content: string,
  key: string,
  caret?: { start: number; end: number } | null,
): { content: string; caret: number } {
  const token = `{{${key}}}`
  const start = caret?.start ?? content.length
  const end = caret?.end ?? content.length
  return {
    content: content.slice(0, start) + token + content.slice(end),
    caret: start + token.length,
  }
}
