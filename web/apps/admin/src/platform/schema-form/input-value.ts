/**
 * 输入框文本与字段值的转换（契约 §3.1）。
 * 数值框是文本输入：整数能精确转换时存为 number，否则原样保留文本，由校验报「请输入整数」；
 * 小数一律存字符串（不经过浮点）。清空存 null。
 */
import type { FieldType, JsonValue } from '@mes/shared'

const INTEGER_TEXT = /^-?\d+$/

export function inputToValue(type: FieldType, text: string): JsonValue {
  if (type === 'integer' || type === 'decimal' || type === 'money') {
    const trimmed = text.trim()
    if (trimmed === '') {
      return null
    }
    if (type === 'integer' && INTEGER_TEXT.test(trimmed)) {
      const parsed = Number(trimmed)
      return Number.isSafeInteger(parsed) ? parsed : trimmed
    }
    return trimmed
  }
  return text === '' ? null : text
}

export function valueToInput(value: JsonValue | undefined): string {
  if (value === undefined || value === null) {
    return ''
  }
  return typeof value === 'string' ? value : String(value)
}
