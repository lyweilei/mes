import type { OperatorAccountDto } from '@mes/api-client'
import type { OpsApiClients } from '@mes/shared'
import { defineStore } from 'pinia'
import { computed, ref } from 'vue'

/** 运营角色（ADR 0073 #1） */
export const SUPER_ADMIN_ROLE = 'super_admin'

/** 外壳数据：当前运营账号。进入应用时加载，退出登录时清空 */
export const useShellStore = defineStore('shell', () => {
  const operator = ref<OperatorAccountDto | null>(null)
  const status = ref<'idle' | 'loading' | 'ready' | 'error'>('idle')
  const isSuperAdmin = computed(() => operator.value?.role === SUPER_ADMIN_ROLE)

  async function load(api: Pick<OpsApiClients, 'auth'>): Promise<void> {
    status.value = 'loading'
    try {
      operator.value = await api.auth.getCurrentOperator()
      status.value = 'ready'
    } catch {
      // 401 由会话失效流程带回登录页；其余失败在页面上提示并可重试
      status.value = 'error'
    }
  }

  function reset(): void {
    operator.value = null
    status.value = 'idle'
  }

  return { operator, status, isSuperAdmin, load, reset }
})
