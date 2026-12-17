import type { CurrentUser, MenuNode } from '@mes/api-client'
import { defineStore } from 'pinia'
import { ref } from 'vue'

import type { ApiClients } from '@/platform/api/api-clients'
import { usePermissionStore } from '@/platform/permission/permission.store'

export type ShellStatus = 'idle' | 'loading' | 'ready' | 'error'

/**
 * 外壳数据（FE-007）：当前用户、菜单树与当前用户的功能权限（FE-101）。进入外壳时加载，退出登录时清空，
 * 同一标签页换账号登录后不会看到上一个账号的数据。
 */
export const useShellStore = defineStore('shell', () => {
  const user = ref<CurrentUser | null>(null)
  const menus = ref<MenuNode[]>([])
  const status = ref<ShellStatus>('idle')
  /** 内容区的重载序号：已经在目标页时点消息跳转，路由不变、页面不会刷新，靠它让内容区重新挂载 */
  const viewNonce = ref(0)
  const permissions = usePermissionStore()

  async function load(api: Pick<ApiClients, 'auth' | 'kernel'>): Promise<void> {
    status.value = 'loading'
    try {
      const [me, tree, mine] = await Promise.all([
        api.auth.getCurrentUser(),
        api.kernel.listMenus(),
        api.kernel.getMyPermissions(),
      ])
      user.value = me
      menus.value = tree
      permissions.apply(mine)
      status.value = 'ready'
    } catch {
      // 401 由会话失效流程带回登录页（ADR 0019 #3）；其余失败在菜单区提示并可重试
      status.value = 'error'
    }
  }

  function reloadView(): void {
    viewNonce.value++
  }

  function reset(): void {
    user.value = null
    menus.value = []
    permissions.reset()
    status.value = 'idle'
  }

  return { user, menus, status, viewNonce, load, reloadView, reset }
})
