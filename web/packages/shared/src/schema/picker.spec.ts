import { describe, expect, it } from 'vitest'

import { pickedTargets, pickerAccess, rebuildPickerRows, isSubmittable } from './picker'
import { toSaveRequest } from './values'
import { readSample } from './test-samples'
import type { FormSchema } from './types'

const process = readSample<FormSchema>('process.form.json')
const users = process.details![0]!

describe('选择器子表', () => {
  it('取已选目标，忽略没有目标的行', () => {
    expect(
      pickedTargets([{ id: 'a', userId: 'u1' }, { id: 'b' }, { id: 'c', userId: '' }], 'userId'),
    ).toEqual(['u1'])
    expect(pickedTargets(null, 'userId')).toEqual([])
  })

  it('重建行：沿用原行 id，新目标为新行，去重，取消的目标不提交', () => {
    const existing = [
      { id: 'r1', userId: 'u1' },
      { id: 'r2', userId: 'u2' },
    ]
    expect(rebuildPickerRows(['u2', 'u3', 'u3'], existing, 'userId')).toEqual([
      { id: 'r2', userId: 'u2' },
      { id: null, userId: 'u3' },
    ])
  })

  it('字段权限：隐藏 / 只读都不可提交', () => {
    expect(pickerAccess(users)).toEqual({ visible: true, locked: false })
    expect(pickerAccess(users, true).locked).toBe(true)
    const hidden = { ...users, fields: [{ ...users.fields[0]!, hidden: true }] }
    expect(pickerAccess(hidden).visible).toBe(false)
    const readonlyColumn = { ...users, fields: [{ ...users.fields[0]!, readonly: true }] }
    expect(pickerAccess(readonlyColumn).locked).toBe(true)
    expect(isSubmittable(users)).toBe(true)
    expect(isSubmittable(hidden)).toBe(false)
    expect(isSubmittable(readonlyColumn)).toBe(false)
    expect(isSubmittable({ ...users, readonly: true })).toBe(false)
  })

  it('保存请求不带不可提交的选择器子表键', () => {
    const schema: FormSchema = {
      ...process,
      details: [{ ...users, readonly: true }, process.details![1]!],
    }
    const request = toSaveRequest(schema, {
      code: 'P1',
      name: 'x',
      reportUsers: [{ id: 'r1', userId: 'u1' }],
      defectItems: [{ id: null, defectItemId: 'd1' }],
    })
    expect(request.values).not.toHaveProperty('reportUsers')
    expect(request.values.defectItems).toEqual([{ id: null, defectItemId: 'd1' }])
  })
})
