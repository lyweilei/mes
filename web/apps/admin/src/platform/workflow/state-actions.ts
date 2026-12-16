import type { AvailableAction } from '@mes/api-client'

/** 加载某单据当前状态下可执行动作的函数（各模块的 `get<对象>Actions` 接口） */
export type ActionsLoader = () => Promise<AvailableAction[]>

/**
 * 状态动作缓存（FE-201）：可执行动作只取决于「对象 + 状态 + 当前用户权限」，与具体单据无关，
 * 列表页同一状态的多行只请求一次。失败不缓存，下次重试。页面级使用，页面销毁即丢弃，权限变化后刷新页面即重新取。
 */
export function createActionsCache() {
  const pending = new Map<string, Promise<AvailableAction[]>>()

  return {
    load(objectCode: string, state: string, loader: ActionsLoader): Promise<AvailableAction[]> {
      const key = `${objectCode}:${state}`
      let promise = pending.get(key)
      if (!promise) {
        promise = loader()
        pending.set(key, promise)
        promise.catch(() => pending.delete(key))
      }
      return promise
    },
    clear(): void {
      pending.clear()
    },
  }
}

export type ActionsCache = ReturnType<typeof createActionsCache>

export type StateTagType = 'primary' | 'success' | 'warning' | 'info' | 'danger'

/** 状态标签的默认配色：按状态代码的通用语义（草稿 / 审核中 / 生效 / 失效 / 停用）；未知状态用 info */
const DEFAULT_TAG_TYPES: Readonly<Record<string, StateTagType>> = {
  draft: 'info',
  in_review: 'warning',
  active: 'success',
  inactive: 'info',
  disabled: 'danger',
}

export function stateTagType(state: string, overrides?: Readonly<Record<string, StateTagType>>) {
  return overrides?.[state] ?? DEFAULT_TAG_TYPES[state] ?? 'info'
}
