import type {
  NotificationRecipientDto,
  NotificationRuleDto,
  SaveNotificationRuleRequest,
} from '@mes/api-client'

/** 与后端一致：单条规则最多 50 个接收人 */
export const MAX_RECIPIENTS = 50

export interface NotificationDraft {
  isEnabled: boolean
  roleIds: string[]
  userIds: string[]
  /** 单据负责人（仅事件提供负责人时可选） */
  owner: boolean
}

export function toDraft(rule: NotificationRuleDto): NotificationDraft {
  const roleIds: string[] = []
  const userIds: string[] = []
  let owner = false
  for (const r of rule.recipients) {
    if (r.kind === 'role' && r.roleId && !roleIds.includes(r.roleId)) {
      roleIds.push(r.roleId)
    } else if (r.kind === 'user' && r.userId && !userIds.includes(r.userId)) {
      userIds.push(r.userId)
    } else if (r.kind === 'owner') {
      owner = true
    }
  }
  return { isEnabled: rule.isEnabled, roleIds, userIds, owner }
}

export const recipientCount = (draft: NotificationDraft): number =>
  draft.roleIds.length + draft.userIds.length + (draft.owner ? 1 : 0)

/** 接收人超过上限时返回 true（保存前拦截，避免白跑一趟请求） */
export const overLimit = (draft: NotificationDraft): boolean =>
  recipientCount(draft) > MAX_RECIPIENTS

export function toSaveRequest(
  draft: NotificationDraft,
  hasOwner: boolean,
  version: number | null,
): SaveNotificationRuleRequest {
  const recipients: NotificationRecipientDto[] = [
    ...draft.roleIds.map((roleId) => ({ kind: 'role', roleId })),
    ...draft.userIds.map((userId) => ({ kind: 'user', userId })),
    // 事件没有负责人时不提交，后端会拒绝
    ...(draft.owner && hasOwner ? [{ kind: 'owner' }] : []),
  ]
  return { isEnabled: draft.isEnabled, recipients, version: version ?? undefined }
}
