import type { CurrentUser, MenuNode } from '@mes/api-client'
import { defineStore } from 'pinia'
import { ref } from 'vue'

import type { ApiClients } from '@/platform/api/api-clients'

export type ShellStatus = 'idle' | 'loading' | 'ready' | 'error'

/**
 * 外壳数据（FE-007）：当前用户与菜单树。进入外壳时加载，退出登录时清空，
 * 同一标签页换账号登录后不会看到上一个账号的数据。
 */
export const useShellStore = defineStore('shell', () => {
  const user = ref<CurrentUser | null>(null)
  const menus = ref<MenuNode[]>([])
  const status = ref<ShellStatus>('idle')

  async function load(api: Pick<ApiClients, 'auth' | 'kernel'>): Promise<void> {
    status.value = 'loading'
    try {
      const [me, tree] = await Promise.all([api.auth.getCurrentUser(), api.kernel.listMenus()])
      user.value = me
      menus.value = tree
      status.value = 'ready'
    } catch {
      // 401 由会话失效流程带回登录页（ADR 0019 #3）；其余失败在菜单区提示并可重试
      status.value = 'error'
    }
  }

  function reset(): void {
    user.value = null
    menus.value = []
    status.value = 'idle'
  }

  return { user, menus, status, load, reset }
})
