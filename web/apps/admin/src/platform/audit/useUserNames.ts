import { reactive } from 'vue'

import { useApi } from '@/platform/api/api-clients'

/** 后端单次解析的 ID 上限（ADR 0067）。 */
const BATCH_SIZE = 100

/**
 * 操作人 / 发起人 / 经手人姓名：日志与审批只存用户 ID（换绑手机号后历史不变，ADR 0033 #1），显示时按 ID 解析并缓存。
 * 走「只要登录」的批量接口 `getUserNames`（ADR 0067），不依赖用户查看权限，已停用的用户也能解析；同一轮的多个 ID 合并成一次请求。
 *
 * - 接口成功但没有该 ID（不存在 / 其他租户）：记空串，由调用方退回「未知用户」，不再重复请求。
 * - 请求失败（网络、5xx 等）：不缓存，下次 `resolve` 会重试；`resolve` 本身不抛错，姓名只是辅助信息，不应打断页面。
 */
export function useUserNames() {
  const api = useApi()
  const names = reactive(new Map<string, string>())
  const inflight = new Map<string, Promise<void>>()

  async function fetchBatch(batch: string[]): Promise<void> {
    try {
      const response = await api.basedata.getUserNames(batch)
      response.items.forEach((item) => names.set(item.id, item.name))
      batch.filter((id) => !names.has(id)).forEach((id) => names.set(id, ''))
    } catch {
      // 请求失败：不写缓存，允许之后重试
    } finally {
      batch.forEach((id) => inflight.delete(id))
    }
  }

  async function resolve(ids: Iterable<string | null | undefined>): Promise<void> {
    const wanted = [...new Set([...ids].filter((id): id is string => !!id))].filter(
      (id) => !names.has(id),
    )
    const waits = new Set<Promise<void>>()
    const fresh: string[] = []
    wanted.forEach((id) => {
      const running = inflight.get(id)
      if (running) {
        waits.add(running)
      } else {
        fresh.push(id)
      }
    })
    for (let start = 0; start < fresh.length; start += BATCH_SIZE) {
      const batch = fresh.slice(start, start + BATCH_SIZE)
      const promise = fetchBatch(batch)
      batch.forEach((id) => inflight.set(id, promise))
      waits.add(promise)
    }
    await Promise.all(waits)
  }

  return { names, resolve }
}
