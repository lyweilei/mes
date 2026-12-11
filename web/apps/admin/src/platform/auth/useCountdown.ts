import { getCurrentScope, onScopeDispose, readonly, ref, type Ref } from 'vue'

export interface Countdown {
  /** 剩余秒数，0 表示未在倒计时 */
  remaining: Readonly<Ref<number>>
  start(seconds: number): void
  stop(): void
}

/**
 * 秒级倒计时（如「60 秒后重新获取」）。按截止时刻计算剩余时间，
 * 标签页在后台被降频时也不会变慢。
 */
export function useCountdown(now: () => number = Date.now): Countdown {
  const remaining = ref(0)
  let timer: ReturnType<typeof setInterval> | undefined

  function clear(): void {
    if (timer !== undefined) {
      clearInterval(timer)
      timer = undefined
    }
  }

  function stop(): void {
    clear()
    remaining.value = 0
  }

  function start(seconds: number): void {
    clear()
    const endAt = now() + Math.max(0, seconds) * 1000
    const tick = () => {
      remaining.value = Math.max(0, Math.ceil((endAt - now()) / 1000))
      if (remaining.value === 0) {
        clear()
      }
    }
    tick()
    if (remaining.value > 0) {
      timer = setInterval(tick, 1000)
    }
  }

  if (getCurrentScope()) {
    onScopeDispose(clear)
  }

  return { remaining: readonly(remaining), start, stop }
}
