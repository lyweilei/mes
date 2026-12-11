import type { FieldChange, FieldDefinitionDto } from '@mes/api-client'

type Translate = (key: string) => string
type Exists = (key: string) => boolean

/** 无值的显示 */
const EMPTY = '-'

const snake = (value: string): string => value.replace(/[A-Z]/g, (c) => `_${c.toLowerCase()}`)

/** 分类、动作的显示名资源键 */
export const categoryKey = (category: string): string => `enum.kernel.audit_category.${category}`
export const actionKey = (action: string): string => `enum.kernel.audit_action.${action}`

/**
 * 变更值的显示文本：空 → `-`，布尔 → 是 / 否，数组逐项用顿号连接，对象退回 JSON。
 * 引用字段在日志里只存 ID（不存显示名快照），按 ID 显示。
 */
export function formatChangeValue(t: Translate, value: unknown): string {
  if (value === null || value === undefined || value === '') {
    return EMPTY
  }
  if (typeof value === 'boolean') {
    return t(value ? 'common.value.yes' : 'common.value.no')
  }
  if (Array.isArray(value)) {
    return value.length === 0 ? EMPTY : value.map((item) => formatChangeValue(t, item)).join('、')
  }
  return typeof value === 'object' ? JSON.stringify(value) : String(value)
}

/**
 * 字段显示名：优先用对象的字段清单（自定义字段是录入的文本，预置字段取资源键）；
 * 没有清单（部门、用户等不可扩展对象）或字段已删除时，按约定键 `field.<对象>.<蛇形键>` 找，最后退回字段键。
 */
export function fieldLabel(
  t: Translate,
  te: Exists,
  objectCode: string | null | undefined,
  key: string,
  definitions: ReadonlyMap<string, FieldDefinitionDto>,
): string {
  const definition = definitions.get(key)
  if (definition?.label) {
    return definition.label
  }
  if (definition?.labelKey && te(definition.labelKey)) {
    return t(definition.labelKey)
  }
  const conventional = `field.${objectCode ?? ''}.${snake(key)}`
  return te(conventional) ? t(conventional) : key
}

/** 是否有可展示的变化 */
export const hasChanges = (changes: readonly FieldChange[]): boolean => changes.length > 0

/** 日志时间按浏览器时区显示到秒（租户时区格式化函数就绪前的处理，07 规范 §7） */
export function formatTime(iso: string): string {
  return new Date(iso).toLocaleString('zh-CN', { hour12: false })
}
