import { describe, expect, it } from 'vitest'

import { DEFECT_ITEMS, REPORT_USERS, rebuildRows, selectedTargets } from './process-api'

describe('selectedTargets', () => {
  it('取子表行里的目标 ID，忽略没有目标的行与非数组', () => {
    expect(
      selectedTargets(
        [{ id: 'r1', userId: 'u1' }, { id: 'r2', userId: null }, { id: null }],
        REPORT_USERS,
      ),
    ).toEqual(['u1'])
    expect(selectedTargets(undefined, REPORT_USERS)).toEqual([])
  })
})

describe('rebuildRows', () => {
  const existing = [
    { id: 'r1', defectItemId: 'd1', ext: { note: 'x' } },
    { id: 'r2', defectItemId: 'd2' },
  ]

  it('没变的目标沿用原行（保留行 id 与自定义字段），新目标为 id: null 的新行', () => {
    expect(rebuildRows(['d1', 'd3'], existing, DEFECT_ITEMS)).toEqual([
      { id: 'r1', defectItemId: 'd1', ext: { note: 'x' } },
      { id: null, defectItemId: 'd3' },
    ])
  })

  it('取消选择的目标其行不再提交，重复目标只保留一行', () => {
    expect(rebuildRows(['d2', 'd2'], existing, DEFECT_ITEMS)).toEqual([
      { id: 'r2', defectItemId: 'd2' },
    ])
    expect(rebuildRows([], existing, DEFECT_ITEMS)).toEqual([])
  })
})
