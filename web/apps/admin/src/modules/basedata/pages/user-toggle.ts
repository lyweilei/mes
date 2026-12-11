import type { UserDto } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'

import type { ApiClients } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

type Translate = (key: string, named?: Record<string, unknown>) => string

/**
 * 启用 / 停用（ADR 0039 #4）：用当前资料原样提交，只改 isEnabled，带 version；停用前确认，启用不确认。
 * 重新启用满额时由后端拒绝并提示已用 / 购买。无论成败都调用 `reload`，让列表与后端一致。
 */
export async function toggleUser(
  api: ApiClients,
  t: Translate,
  user: UserDto,
  reload: () => Promise<void>,
): Promise<void> {
  const enabling = !user.isEnabled
  if (!enabling) {
    const confirmed = await ElMessageBox.confirm(
      t('ui.basedata.user.disable_confirm', { name: user.name }),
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
    await api.basedata.updateUser(user.id, {
      account: user.account,
      phone: user.phone,
      name: user.name,
      departmentIds: user.departmentIds,
      isEnabled: enabling,
      version: user.version,
    })
    ElMessage.success(t('common.message.saved'))
  } catch (error) {
    notifyError(error, t)
  }
  await reload()
}
