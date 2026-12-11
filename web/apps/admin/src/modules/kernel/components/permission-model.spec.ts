import { describe, expect, it } from 'vitest'

import {
  fieldRuleKey,
  fieldRulesFromMap,
  fieldRulesToMap,
  groupPermissions,
  scopesFromMap,
  scopesToMap,
  setCodes,
  withEntry,
} from './permission-model'

const item = (code: string, module: string) => ({ code, nameKey: `perm.${code}`, module })

describe('permission-model', () => {
  it('权限目录按模块 → 对象分组，动作取最后一段', () => {
    const groups = groupPermissions([
      item('basedata.material.view', 'basedata'),
      item('basedata.material.create', 'basedata'),
      item('basedata.material_category.view', 'basedata'),
      item('kernel.role.view', 'kernel'),
    ])

    expect(groups.map((g) => g.module)).toEqual(['basedata', 'kernel'])
    expect(groups[0]?.objects.map((o) => o.object)).toEqual(['material', 'material_category'])
    expect(groups[0]?.objects[0]?.entries.map((e) => e.action)).toEqual(['view', 'create'])
  })

  it('批量勾选 / 取消保持唯一', () => {
    expect(setCodes(['a'], ['a', 'b'], true).sort()).toEqual(['a', 'b'])
    expect(setCodes(['a', 'b'], ['a'], false)).toEqual(['b'])
  })

  it('数据范围与字段规则在列表与映射间互转', () => {
    const scopes = [{ objectCode: 'basedata.user', scope: 'self' }]
    expect(scopesFromMap(scopesToMap(scopes))).toEqual(scopes)

    const rules = [{ objectCode: 'basedata.material', fieldKey: 'ext.a|b', access: 'hidden' }]
    expect(fieldRulesFromMap(fieldRulesToMap(rules))).toEqual(rules)
    expect(fieldRuleKey('o', 'k')).toBe('o|k')
  })

  it('withEntry 设置与清除', () => {
    expect(withEntry({ a: 'x' }, 'b', 'y')).toEqual({ a: 'x', b: 'y' })
    expect(withEntry({ a: 'x' }, 'a', null)).toEqual({})
    expect(withEntry({ a: 'x' }, 'a', '')).toEqual({})
  })
})
