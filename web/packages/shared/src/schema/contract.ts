import type { FieldBase, FieldType, FilterOperator } from './types'

/** 当前契约版本（契约 §2），与后端 SchemaContract.Version 一致 */
export const SCHEMA_CONTRACT_VERSION = '1.4'

/** 前端支持的主版本 */
export const SCHEMA_MAJOR_VERSION = 1

/** 每页条数上限与默认值（01 规范 §6） */
export const MAX_PAGE_SIZE = 200
export const DEFAULT_PAGE_SIZE = 20

/** in / notIn 一次最多的取值个数 */
export const MAX_IN_VALUES = 200

/** 契约版本是否受支持：格式为「主.次」，主版本与前端一致（契约 §2） */
export function isSupportedSchemaVersion(version: string | null | undefined): boolean {
  const match = /^(\d+)\.(\d+)$/.exec(version ?? '')
  return match !== null && Number(match[1]) === SCHEMA_MAJOR_VERSION
}

/**
 * 类型 × 运算符矩阵（契约 §7.2）。权威副本为 docs/contracts/samples/filter-operators.json，
 * 后端 FilterOperatorMatrix 有同样一份，两端测试保证与之一致。每行第一项为默认运算符。
 */
export const FILTER_OPERATORS: Readonly<
  Record<Exclude<FieldType, 'formula'>, readonly FilterOperator[]>
> = {
  text: ['contains', 'eq', 'ne', 'notContains', 'startsWith', 'in', 'isEmpty', 'isNotEmpty'],
  textarea: ['contains', 'notContains', 'isEmpty', 'isNotEmpty'],
  integer: ['eq', 'ne', 'gt', 'gte', 'lt', 'lte', 'between', 'isEmpty', 'isNotEmpty'],
  decimal: ['eq', 'ne', 'gt', 'gte', 'lt', 'lte', 'between', 'isEmpty', 'isNotEmpty'],
  date: ['between', 'eq', 'gte', 'lte', 'isEmpty', 'isNotEmpty'],
  datetime: ['between', 'gte', 'lt', 'isEmpty', 'isNotEmpty'],
  select: ['eq', 'ne', 'in', 'notIn', 'isEmpty', 'isNotEmpty'],
  multiSelect: ['contains', 'in', 'notIn', 'isEmpty', 'isNotEmpty'],
  multiReference: ['contains', 'in', 'notIn', 'isEmpty', 'isNotEmpty'],
  switch: ['eq'],
  reference: ['eq', 'ne', 'in', 'notIn', 'isEmpty', 'isNotEmpty'],
  attachment: ['isEmpty', 'isNotEmpty'],
  money: ['eq', 'ne', 'gt', 'gte', 'lt', 'lte', 'between', 'isEmpty', 'isNotEmpty'],
  image: ['isEmpty', 'isNotEmpty'],
}

/** 参与运算符矩阵与值校验的有效类型：计算字段取其结果类型 */
export function effectiveType(field: Pick<FieldBase, 'type' | 'formula'>): FieldType {
  return field.type === 'formula' && field.formula ? field.formula.resultType : field.type
}

/** 字段允许的运算符（计算字段按结果类型） */
export function operatorsFor(
  field: Pick<FieldBase, 'type' | 'formula'>,
): readonly FilterOperator[] {
  const type = effectiveType(field)
  return type === 'formula' ? [] : FILTER_OPERATORS[type]
}

/** 是否可排序（契约 §7.3） */
export function isSortableType(type: FieldType): boolean {
  return (
    type !== 'multiSelect' &&
    type !== 'multiReference' &&
    type !== 'textarea' &&
    type !== 'attachment' &&
    type !== 'image'
  )
}
