/**
 * 子表数量列的即时舍入（契约 §3.5、ADR 0057 第 9 条）：前端只做即时预览，落库以服务端内核舍入为准。
 */
import { roundQuantity, type FormFieldSchema, type JsonValue, type RoundingRule } from '@mes/shared'

const RULES = new Set<string>(['half_up', 'up', 'down'])

export interface QuantityRule {
  scale: number
  rule: RoundingRule
}

/** 单位来源记录的属性里取舍入规则；缺少 scale / roundingRule 时返回 null（不舍入，只按 scale 校验） */
export function unitRule(attrs: Record<string, JsonValue> | null | undefined): QuantityRule | null {
  const scale = attrs?.scale
  const rule = attrs?.roundingRule
  if (
    typeof scale === 'number' &&
    Number.isInteger(scale) &&
    scale >= 0 &&
    scale <= 6 &&
    typeof rule === 'string' &&
    RULES.has(rule)
  ) {
    return { scale, rule: rule as RoundingRule }
  }
  return null
}

/** 字段的舍入规则：固定单位直接取配置，随单位变化时取 unitAttrs */
export function quantityRule(
  field: FormFieldSchema,
  unitAttrs?: Record<string, JsonValue> | null,
): QuantityRule | null {
  const quantity = field.quantity
  if (field.type !== 'decimal' || !quantity) {
    return null
  }
  if (quantity.unitFrom) {
    return unitRule(unitAttrs)
  }
  return quantity.scale != null && quantity.roundingRule
    ? { scale: quantity.scale, rule: quantity.roundingRule }
    : null
}

/** 按规则舍入十进制字符串；值为空、格式不对或没有规则时原样返回（格式错误交给校验） */
export function roundByRule(
  value: JsonValue | undefined,
  rule: QuantityRule | null,
): JsonValue | undefined {
  if (!rule || typeof value !== 'string' || value.trim() === '') {
    return value
  }
  return roundQuantity(value, rule.scale, rule.rule) ?? value
}
