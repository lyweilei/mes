import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope } from 'vue'

import { useCountdown } from './useCountdown'

describe('useCountdown', () => {
  beforeEach(() => {
    vi.useFakeTimers()
  })
  afterEach(() => {
    vi.useRealTimers()
  })

  it('按秒递减到 0 后停止', () => {
    const countdown = useCountdown()
    countdown.start(3)
    expect(countdown.remaining.value).toBe(3)
    vi.advanceTimersByTime(1000)
    expect(countdown.remaining.value).toBe(2)
    vi.advanceTimersByTime(2000)
    expect(countdown.remaining.value).toBe(0)
    expect(vi.getTimerCount()).toBe(0)
  })

  it('按截止时刻计算：计时器被延迟时直接跳到正确的剩余秒数', () => {
    const countdown = useCountdown()
    countdown.start(60)
    vi.setSystemTime(Date.now() + 45_000)
    vi.advanceTimersByTime(1000)
    expect(countdown.remaining.value).toBe(14)
  })

  it('重新开始覆盖原倒计时；stop 归零', () => {
    const countdown = useCountdown()
    countdown.start(10)
    countdown.start(5)
    expect(countdown.remaining.value).toBe(5)
    expect(vi.getTimerCount()).toBe(1)
    countdown.stop()
    expect(countdown.remaining.value).toBe(0)
    expect(vi.getTimerCount()).toBe(0)
  })

  it('0 或负数不启动', () => {
    const countdown = useCountdown()
    countdown.start(0)
    countdown.start(-1)
    expect(countdown.remaining.value).toBe(0)
    expect(vi.getTimerCount()).toBe(0)
  })

  it('所在作用域销毁时清理计时器', () => {
    const scope = effectScope()
    const countdown = scope.run(() => useCountdown())!
    countdown.start(10)
    scope.stop()
    expect(vi.getTimerCount()).toBe(0)
  })
})
