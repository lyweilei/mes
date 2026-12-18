import type { RecordData } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'

import type { ApiClients } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

type Translate = (key: string, named?: Record<string, unknown>) => string

export const USER_ACTIVE = 'active'
export const USER_DISABLED = 'disabled'

/** 用户行是否启用（状态字段 `status`，ADR 0087） */
export const isUserEnabled = (user: RecordData): boolean => user.values.status === USER_ACTIVE

/**
 * 启用 / 停用（ADR 0039 #4）：重新读取最新资料后原样提交，只改状态，带 version；停用前确认，启用不确认。
 * 重新启用满额时由后端拒绝并提示已用 / 购买。无论成败都调用 `reload`，让列表与后端一致。
 */
export async function toggleUser(
  api: ApiClients,
  t: Translate,
  user: RecordData,
  reload: () => Promise<void>,
): Promise<void> {
  const enabling = !isUserEnabled(user)
  if (!enabling) {
    const confirmed = await ElMessageBox.confirm(
      t('ui.basedata.user.disable_confirm', { name: String(user.values.name ?? '') }),
      {
        type: 'warning',
        confirmButtonText: t('ui.basedata.user.action.disable'),
        cancelButtonText: t('common.action.cancel'),
      },
    ).then(
      () => true,
      () => false,
    )
    if (!confirmed) {
      return
    }
  }
  try {
    const current = await api.basedata.getUser(user.id)
    const { account, name, phone, departmentIds } = current.values
    await api.basedata.updateUser(user.id, {
      values: {
        account: account ?? null,
        name: name ?? null,
        phone: phone ?? null,
        departmentIds: departmentIds ?? [],
        status: enabling ? USER_ACTIVE : USER_DISABLED,
      },
      version: current.version,
    })
    ElMessage.success(t('common.message.saved'))
  } catch (error) {
    notifyError(error, t)
  }
  await reload()
}
