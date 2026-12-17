import type { NotificationDto } from '@mes/api-client'

/** 具体消息（按标题键）的跳转目标；没有登记的按分类兜底，再没有就只标记已读、不跳转 */
const TITLE_ROUTES: Readonly<Record<string, string>> = {
  'ui.kernel.notification.approval_todo.title': '/kernel/approval-center',
  'ui.kernel.notification.approval_suspended.title': '/kernel/approval-exception',
}

const CATEGORY_ROUTES: Readonly<Record<string, string>> = {
  approval: '/kernel/approval-center',
}

/** 消息关联的页面路径（单据所在页）；无关联页面时为 null */
export function messageRoute(
  message: Pick<NotificationDto, 'titleKey' | 'category'>,
): string | null {
  return TITLE_ROUTES[message.titleKey] ?? CATEGORY_ROUTES[message.category] ?? null
}
