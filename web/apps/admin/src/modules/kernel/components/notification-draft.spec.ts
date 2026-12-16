import type { NotificationRuleDto } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import { MAX_RECIPIENTS, overLimit, toDraft, toSaveRequest } from './notification-draft'

const rule: NotificationRuleDto = {
  eventCode: 'basedata.bom_submitted',
  nameKey: 'notification.basedata.bom_submitted',
  hasOwner: true,
  isEnabled: true,
  isConfigured: true,
  version: 3,
  recipients: [
    { kind: 'role', roleId: 'r1' },
    { kind: 'role', roleId: 'r1' },
    { kind: 'user', userId: 'u1' },
    { kind: 'owner' },
  ],
}

describe('notification-draft', () => {
  it('接收人按类型归并并去重', () => {
    expect(toDraft(rule)).toEqual({
      isEnabled: true,
      roleIds: ['r1'],
      userIds: ['u1'],
      owner: true,
    })
  })

  it('保存请求带回 version 与全部接收人', () => {
    expect(toSaveRequest(toDraft(rule), true, 3)).toEqual({
      isEnabled: true,
      version: 3,
      recipients: [
        { kind: 'role', roleId: 'r1' },
        { kind: 'user', userId: 'u1' },
        { kind: 'owner' },
      ],
    })
  })

  it('事件没有负责人时不提交负责人；首次保存不带 version', () => {
    const request = toSaveRequest(toDraft(rule), false, null)
    expect(request.recipients).not.toContainEqual({ kind: 'owner' })
    expect(request.version).toBeUndefined()
  })

  it('接收人超过上限时判定超限', () => {
    const roleIds = Array.from({ length: MAX_RECIPIENTS }, (_, i) => `r${i}`)
    expect(overLimit({ isEnabled: true, roleIds, userIds: [], owner: false })).toBe(false)
    expect(overLimit({ isEnabled: true, roleIds, userIds: [], owner: true })).toBe(true)
  })
})
