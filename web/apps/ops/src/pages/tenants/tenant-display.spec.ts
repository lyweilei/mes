import { describe, expect, it } from 'vitest'

import { moduleLabel, phaseTagType, stepModuleCode, tenantPhase } from './tenant-display'

const base = {
  status: 'active',
  validUntil: '2026-12-31T00:00:00Z',
  graceEndsAt: '2027-01-15T00:00:00Z',
}

describe('tenantPhase', () => {
  it('按有效期与宽限期划分阶段', () => {
    expect(tenantPhase(base, new Date('2026-12-01T00:00:00Z'))).toBe('valid')
    expect(tenantPhase(base, new Date('2027-01-05T00:00:00Z'))).toBe('grace')
    expect(tenantPhase(base, new Date('2027-02-01T00:00:00Z'))).toBe('expired')
    expect(tenantPhase({ ...base, status: 'disabled' }, new Date('2026-12-01T00:00:00Z'))).toBe(
      'disabled',
    )
  })

  it('标签类型随阶段变化', () => {
    expect(phaseTagType('valid')).toBe('success')
    expect(phaseTagType('grace')).toBe('warning')
    expect(phaseTagType('expired')).toBe('danger')
    expect(phaseTagType('disabled')).toBe('info')
  })
})

describe('开通步骤与模块名', () => {
  it('解析模块步骤', () => {
    expect(stepModuleCode('module:basedata')).toBe('basedata')
    expect(stepModuleCode('config_package')).toBeNull()
  })

  it('未登记的模块回退为代码', () => {
    const t = (k: string) => `T(${k})`
    expect(moduleLabel('a', t, () => true)).toBe('T(ui.ops.tenant.module.a)')
    expect(moduleLabel('a', t, () => false)).toBe('a')
  })
})
