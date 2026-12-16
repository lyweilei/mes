/**
 * 记录值的读写（契约 §3.2、§6）：字段键同时是值路径，自定义字段 `ext.{编码}` 位于 `values.ext` 下。
 */
import { isSubmittable } from './picker'
import type { FormSchema, JsonValue, RecordData, SaveRecordRequest } from './types'

type Values = Record<string, JsonValue>

/**
 * 深拷贝 JSON 值。值可能是 Vue 的响应式代理（structuredClone 不接受代理），而记录值按契约只含 JSON，
 * 因此按 JSON 拷贝
 */
export function cloneJson<T extends JsonValue | Values>(value: T): T {
  return JSON.parse(JSON.stringify(value)) as T
}

function isObject(value: JsonValue | undefined): value is { [key: string]: JsonValue } {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** 按字段键取值；路径上任一层不存在时返回 undefined（等同 null，契约 §1） */
export function getFieldValue(values: Values, key: string): JsonValue | undefined {
  let current: JsonValue | undefined = values
  for (const segment of key.split('.')) {
    if (!isObject(current)) {
      return undefined
    }
    current = current[segment]
  }
  return current
}

/** 按字段键写值，路径上缺少的中间对象会自动创建 */
export function setFieldValue(values: Values, key: string, value: JsonValue): void {
  const segments = key.split('.')
  const last = segments.pop() as string
  let target: Values = values
  for (const segment of segments) {
    const next = target[segment]
    if (!isObject(next)) {
      const created: Values = {}
      target[segment] = created
      target = created
    } else {
      target = next
    }
  }
  target[last] = value
}

/**
 * 表单初始值：编辑 / 查看时为记录值的副本；新建时填入字段的 `defaultValue`（契约 §4.1）。
 * `defaultValue` 为 `null` 等同省略（契约 §2：空值字段可省略），不算默认值。
 */
export function createFormValues(schema: FormSchema, record?: Pick<RecordData, 'values'>): Values {
  const values: Values = record ? cloneJson(record.values) : {}
  for (const detail of schema.details ?? []) {
    if (!Array.isArray(values[detail.key])) {
      values[detail.key] = []
    }
  }
  if (schema.mode === 'create') {
    for (const field of schema.fields) {
      const initial = field.defaultValue
      if (
        initial !== undefined &&
        initial !== null &&
        getFieldValue(values, field.key) === undefined
      ) {
        setFieldValue(values, field.key, cloneJson(initial))
      }
    }
  }
  return values
}

/**
 * 保存请求（契约 §6.2）：提交表单中全部字段的当前值（含 hidden、readonly 原样回传），不提交计算字段；
 * 不在表单里的值不提交（后端把不认识的字段视为越权）。
 */
export function toSaveRequest(
  schema: FormSchema,
  values: Values,
  version?: number | null,
): SaveRecordRequest {
  const payload: Values = {}
  for (const field of schema.fields) {
    if (field.type === 'formula') {
      continue
    }
    const value = getFieldValue(values, field.key)
    if (value !== undefined) {
      setFieldValue(payload, field.key, cloneJson(value))
    }
  }
  for (const detail of schema.details ?? []) {
    if (!isSubmittable(detail)) {
      continue
    }
    const rows = Array.isArray(values[detail.key]) ? (values[detail.key] as JsonValue[]) : []
    payload[detail.key] = rows.flatMap((row) => {
      if (typeof row !== 'object' || row === null || Array.isArray(row)) {
        return []
      }
      const out: Values = { id: typeof row.id === 'string' ? row.id : null }
      for (const column of detail.fields) {
        const value = column.type === 'formula' ? undefined : getFieldValue(row, column.key)
        if (value !== undefined) {
          setFieldValue(out, column.key, cloneJson(value))
        }
      }
      return [out]
    })
  }
  return version == null ? { values: payload } : { version, values: payload }
}
