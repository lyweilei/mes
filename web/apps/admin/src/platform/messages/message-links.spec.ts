import { describe, expect, it } from 'vitest'

import { messageRoute } from './message-links'

describe('messageRoute', () => {
  it('按标题键跳到对应页面', () => {
    expect(
      messageRoute({
        titleKey: 'ui.kernel.notification.approval_suspended.title',
        category: 'approval',
      }),
    ).toBe('/kernel/approval-exception')
  })

  it('标题键未登记时按分类兜底，都没有则不跳转', () => {
    expect(messageRoute({ titleKey: 'x', category: 'approval' })).toBe('/kernel/approval-center')
    expect(messageRoute({ titleKey: 'x', category: 'other' })).toBeNull()
  })
})
