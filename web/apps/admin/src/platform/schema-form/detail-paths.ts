/**
 * 明细字段路径（契约 §3.5）：`row.` 前缀指同一行的列，无前缀指表头字段。
 */
import {
  getFieldValue,
  isEmptyValue,
  setFieldValue,
  type FormDetail,
  type FormFieldSchema,
  type JsonValue,
} from '@mes/shared'

import { quantityRule, roundByRule } from './detail-quantity'

type Values = Record<string, JsonValue>

export function pathValue(path: string, row: Values, header: Values): JsonValue | undefined {
  return path.startsWith('row.') ? getFieldValue(row, path.slice(4)) : getFieldValue(header, path)
}

/** reference.params 解析：任一来源为空返回 null（不发请求，候选为空）；没有 params 返回 undefined */
export function lookupExtra(
  column: FormFieldSchema,
  row: Values,
  header: Values,
): Record<string, string | string[]> | undefined | null {
  const params = column.reference?.params
  if (!params) {
    return undefined
  }
  const extra: Record<string, string | string[]> = {}
  for (const [name, path] of Object.entries(params)) {
    const value = pathValue(path, row, header)
    if (isEmptyValue(value)) {
      return null
    }
    extra[name] = Array.isArray(value) ? value.map(String) : String(value)
  }
  return extra
}

/**
 * 选定引用后改写该行（契约 §3.5）：fill 带出——目标为空或用户没手动改过才写；依赖该单位的数量列重新舍入。
 * 返回目标是表头字段的带出结果（路径, 值），由调用方写入表头（表头目标仅在为空时带出）。
 */
export function applyPick(
  detail: FormDetail,
  row: Values,
  column: FormFieldSchema,
  attrs: Record<string, JsonValue> | null,
  header: Values,
  isTouched: (columnKey: string) => boolean,
): [string, JsonValue][] {
  const headerFills: [string, JsonValue][] = []
  for (const [target, name] of Object.entries(column.reference?.fill ?? {})) {
    if (!attrs || !(name in attrs)) {
      continue
    }
    const value = attrs[name] as JsonValue
    if (target.startsWith('row.')) {
      const path = target.slice(4)
      if (isEmptyValue(getFieldValue(row, path)) || !isTouched(path)) {
        setFieldValue(row, path, value)
      }
    } else if (isEmptyValue(getFieldValue(header, target))) {
      headerFills.push([target, value])
    }
  }
  for (const other of detail.fields) {
    // 只读列不改写：服务端会拒绝只读字段的修改，舍入以保存时的服务端为准
    if (other.quantity?.unitFrom === `row.${column.key}` && other.readonly !== true) {
      const rounded = roundByRule(getFieldValue(row, other.key), quantityRule(other, attrs))
      if (rounded !== undefined) {
        setFieldValue(row, other.key, rounded)
      }
    }
  }
  return headerFills
}

/**
 * 行的前端标识与行数组对齐：有 id 的行用 id，新行沿用原有临时编号或生成新的；
 * 已对齐（增删、调序时调用方同步移动了标识）则原样返回。
 */
export function alignKeys(rows: Values[], keys: string[], newKey: () => string): string[] {
  const aligned =
    keys.length === rows.length &&
    rows.every((row, i) => typeof row.id !== 'string' || keys[i] === row.id)
  if (aligned) {
    return keys
  }
  return rows.map((row, i) =>
    typeof row.id === 'string' ? row.id : keys[i]?.startsWith('new-') ? keys[i]! : newKey(),
  )
}
