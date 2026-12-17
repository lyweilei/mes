import { describe, expect, it } from 'vitest'

import { diffTagType, sectionLabel, warningText } from './config-package-display'

describe('config-package-display', () => {
  it('差异状态映射标签类型', () => {
    expect(diffTagType('added')).toBe('success')
    expect(diffTagType('changed')).toBe('warning')
    expect(diffTagType('demoted')).toBe('warning')
    expect(diffTagType('unchanged')).toBe('info')
  })

  it('未登记的分区与提示回退为原键', () => {
    const t = (key: string) => `T:${key}`
    const te = (key: string) => key.endsWith('known')
    expect(sectionLabel('known', t, te)).toBe('T:ui.ops.config_package.section.known')
    expect(sectionLabel('future', t, te)).toBe('future')
    expect(warningText('x.known', t, te)).toBe('T:x.known')
    expect(warningText('x.other', t, te)).toBe('x.other')
  })
})
