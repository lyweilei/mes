import type { DataScopeRuleDto, FieldRuleDto, PermissionItemDto } from '@mes/api-client'

export const DATA_SCOPES = ['self', 'department', 'department_and_children', 'all'] as const
export const FIELD_ACCESS = ['hidden', 'readonly'] as const
export type FieldAccessValue = (typeof FIELD_ACCESS)[number]

export interface PermissionEntry {
  code: string
  nameKey: string
  /** 权限码最后一段，如 `view` */
  action: string
}
export interface PermissionObject {
  /** `<模块>.<对象>` */
  key: string
  module: string
  object: string
  entries: PermissionEntry[]
}
export interface PermissionModule {
  module: string
  objects: PermissionObject[]
}

/**
 * 权限目录 → 「模块 → 对象 → 动作」分组（权限码约定 `<模块>.<对象>.<动作>`，规范 07 §2）；
 * 对象名可能含点之外的下划线，动作取最后一段。组与项保持目录里的顺序。
 */
export function groupPermissions(items: readonly PermissionItemDto[]): PermissionModule[] {
  const modules = new Map<string, Map<string, PermissionObject>>()
  for (const item of items) {
    const parts = item.code.split('.')
    const action = parts.at(-1) ?? item.code
    const object = parts.slice(1, -1).join('.') || parts[0] || item.code
    const objects = modules.get(item.module) ?? new Map<string, PermissionObject>()
    modules.set(item.module, objects)
    const key = `${item.module}.${object}`
    const group = objects.get(key) ?? { key, module: item.module, object, entries: [] }
    objects.set(key, group)
    group.entries.push({ code: item.code, nameKey: item.nameKey, action })
  }
  return [...modules.entries()].map(([module, objects]) => ({
    module,
    objects: [...objects.values()],
  }))
}

/** 勾选 / 取消一批权限码，返回新数组（保持唯一） */
export function setCodes(
  current: readonly string[],
  codes: readonly string[],
  checked: boolean,
): string[] {
  const rest = current.filter((c) => !codes.includes(c))
  return checked ? [...rest, ...codes] : rest
}

/** 对象的数据范围覆盖：`objectCode → scope`；未覆盖的跟随角色默认范围 */
export function scopesToMap(rules: readonly DataScopeRuleDto[]): Record<string, string> {
  return Object.fromEntries(rules.map((r) => [r.objectCode, r.scope]))
}
export function scopesFromMap(map: Readonly<Record<string, string>>): DataScopeRuleDto[] {
  return Object.entries(map).map(([objectCode, scope]) => ({ objectCode, scope }))
}

/** 字段规则：键 `objectCode|fieldKey`，没有规则即可编辑 */
export const fieldRuleKey = (objectCode: string, fieldKey: string): string =>
  `${objectCode}|${fieldKey}`

export function fieldRulesToMap(rules: readonly FieldRuleDto[]): Record<string, string> {
  return Object.fromEntries(rules.map((r) => [fieldRuleKey(r.objectCode, r.fieldKey), r.access]))
}
export function fieldRulesFromMap(map: Readonly<Record<string, string>>): FieldRuleDto[] {
  return Object.entries(map).map(([key, access]) => {
    const index = key.indexOf('|')
    return { objectCode: key.slice(0, index), fieldKey: key.slice(index + 1), access }
  })
}

/** 设置（或清除）某个键的取值，返回新对象；`value` 为空串 / null 视为清除 */
export function withEntry(
  map: Readonly<Record<string, string>>,
  key: string,
  value: string | null,
): Record<string, string> {
  const rest = Object.fromEntries(Object.entries(map).filter(([k]) => k !== key))
  return value ? { ...rest, [key]: value } : rest
}
