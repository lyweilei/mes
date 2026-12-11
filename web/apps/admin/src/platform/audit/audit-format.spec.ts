import type { FieldDefinitionDto } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import { actionKey, categoryKey, fieldLabel, formatChangeValue } from './audit-format'

const t = (key: string) => `t:${key}`

describe('audit-format', () => {
  it('变更值：空、布尔、数组、对象、其他', () => {
    expect(formatChangeValue(t, null)).toBe('-')
    expect(formatChangeValue(t, '')).toBe('-')
    expect(formatChangeValue(t, true)).toBe('t:common.value.yes')
    expect(formatChangeValue(t, [])).toBe('-')
    expect(formatChangeValue(t, ['a', 1, false])).toBe('a、1、t:common.value.no')
    expect(formatChangeValue(t, { a: 1 })).toBe('{"a":1}')
    expect(formatChangeValue(t, 12)).toBe('12')
  })

  it('字段名：自定义文本 > 字段清单资源键 > 约定键 > 字段键', () => {
    const defs = new Map<string, FieldDefinitionDto>([
      ['ext.a', { key: 'ext.a', label: '客户料号' } as FieldDefinitionDto],
      ['code', { key: 'code', labelKey: 'field.x.code' } as FieldDefinitionDto],
    ])
    const te = (key: string) =>
      key === 'field.x.code' || key === 'field.basedata.department.leader_user_id'
    expect(fieldLabel(t, te, 'o', 'ext.a', defs)).toBe('客户料号')
    expect(fieldLabel(t, te, 'o', 'code', defs)).toBe('t:field.x.code')
    expect(fieldLabel(t, te, 'basedata.department', 'leaderUserId', new Map())).toBe(
      't:field.basedata.department.leader_user_id',
    )
    expect(fieldLabel(t, te, 'o', 'unknownKey', new Map())).toBe('unknownKey')
  })

  it('分类与动作资源键', () => {
    expect(categoryKey('import_export')).toBe('enum.kernel.audit_category.import_export')
    expect(actionKey('login')).toBe('enum.kernel.audit_action.login')
  })
})
