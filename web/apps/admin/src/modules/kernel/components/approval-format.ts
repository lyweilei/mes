import type { ApprovalSuspendReasonDto } from '@mes/api-client'

export type ApprovalTab = 'todo' | 'done' | 'started'

export type TagType = 'primary' | 'success' | 'warning' | 'info' | 'danger'

/** 待办状态（pending / approved / rejected / transferred / canceled）与流程状态的标签配色；未知状态用 info */
const TASK_TAGS: Readonly<Record<string, TagType>> = {
  pending: 'warning',
  approved: 'success',
  rejected: 'danger',
  transferred: 'info',
  canceled: 'info',
}

const INSTANCE_TAGS: Readonly<Record<string, TagType>> = {
  pending: 'warning',
  approved: 'success',
  rejected: 'danger',
  withdrawn: 'info',
  suspended: 'danger',
  returned: 'warning',
}

export const taskStatusKey = (status: string): string =>
  `enum.kernel.approval_task_status.${status}`
export const instanceStatusKey = (status: string): string =>
  `enum.kernel.approval_instance_status.${status}`
export const taskTagType = (status: string): TagType => TASK_TAGS[status] ?? 'info'
export const instanceTagType = (status: string): TagType => INSTANCE_TAGS[status] ?? 'info'

/** 单据显示：对象名 + 单据标签（没有标签时只显示对象名） */
export const objectNameKey = (objectCode: string): string => `approval.${objectCode}`

/** 挂起原因的资源键与占位符参数 */
export function suspendReasonText(
  t: (key: string, args?: Record<string, string>) => string,
  reason: ApprovalSuspendReasonDto,
): string {
  return t(`ui.kernel.approval.reason.${reason.key}`, { ...reason.args })
}

/** 时间显示为本地时间的「年-月-日 时:分」；无值为 `-` */
export function formatTime(value: string | null | undefined): string {
  if (!value) {
    return '-'
  }
  const d = new Date(value)
  const p = (n: number): string => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`
}
