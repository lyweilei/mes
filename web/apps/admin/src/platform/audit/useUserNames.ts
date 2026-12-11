import { reactive } from 'vue'

import { useApi } from '@/platform/api/api-clients'

/**
 * 操作人姓名：日志只存用户 ID（换绑手机号后历史不变，ADR 0033 #1），显示时按 ID 解析并缓存。
 * 取不到的（不在数据范围内、已无权限）显示为空，由调用方退回「未知用户」。
 */
export function useUserNames() {
  const api = useApi()
  const names = reactive(new Map<string, string>())
  const pending = new Set<string>()

  async function resolve(ids: Iterable<string | null | undefined>): Promise<void> {
    const wanted = [...new Set([...ids].filter((id): id is string => !!id))].filter(
      (id) => !names.has(id) && !pending.has(id),
    )
    wanted.forEach((id) => pending.add(id))
    const found = await Promise.allSettled(wanted.map((id) => api.basedata.getUser(id)))
    found.forEach((result, index) => {
      pending.delete(wanted[index] as string)
      if (result.status === 'fulfilled') {
        names.set(result.value.id, result.value.name)
      } else {
        // 记空串，避免对取不到的 ID 反复请求
        names.set(wanted[index] as string, '')
      }
    })
  }

  return { names, resolve }
}
