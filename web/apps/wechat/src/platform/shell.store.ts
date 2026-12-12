import type { CurrentUser } from '@mes/api-client'
import { createPermissions, type ApiClients } from '@mes/shared'
import { defineStore } from 'pinia'
import { ref } from 'vue'

/** 当前用户的功能权限；逻辑与后台端共用（`@mes/shared` 的 `createPermissions`） */
export const usePermissionStore = defineStore('permission', () => createPermissions())

/** 外壳数据：当前用户与功能权限。进入应用时加载，退出登录时清空 */
export const useShellStore = defineStore('shell', () => {
  const user = ref<CurrentUser | null>(null)
  const status = ref<'idle' | 'loading' | 'ready' | 'error'>('idle')
  const permissions = usePermissionStore()

  async function load(api: Pick<ApiClients, 'auth' | 'kernel'>): Promise<void> {
    status.value = 'loading'
    try {
      const [me, mine] = await Promise.all([
        api.auth.getCurrentUser(),
        api.kernel.getMyPermissions(),
      ])
      user.value = me
      permissions.apply(mine)
      status.value = 'ready'
    } catch {
      // 401 由会话失效流程带回登录页；其余失败在页面上提示并可重试
      status.value = 'error'
    }
  }

  function reset(): void {
    user.value = null
    status.value = 'idle'
    permissions.reset()
  }

  return { user, status, load, reset }
})
