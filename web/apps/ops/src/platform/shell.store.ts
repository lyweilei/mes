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

  /** 加载序号：reset 与新的加载都会使在途的加载作废，旧会话的响应不能写回 */
  let generation = 0

  async function load(api: Pick<OpsApiClients, 'auth'>): Promise<void> {
    const current = ++generation
    status.value = 'loading'
    try {
      const loaded = await api.auth.getCurrentOperator()
      if (current !== generation) {
        return
      }
      operator.value = loaded
      status.value = 'ready'
    } catch {
      if (current !== generation) {
        return
      }
      // 401 由会话失效流程带回登录页；其余失败在页面上提示并可重试
      status.value = 'error'
    }
  }

  function reset(): void {
    generation++
    operator.value = null
    status.value = 'idle'
  }

  return { operator, status, isSuperAdmin, load, reset }
})
