import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { REVOKE_DELAY_MS, saveFile } from './download'

describe('saveFile', () => {
  const clicked: { href: string; download: string; attached: boolean }[] = []

  beforeEach(() => {
    vi.useFakeTimers()
    clicked.length = 0
    URL.createObjectURL = vi.fn(() => 'blob:test')
    URL.revokeObjectURL = vi.fn()
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement,
    ) {
      clicked.push({ href: this.href, download: this.download, attached: this.isConnected })
    })
  })

  afterEach(() => {
    vi.useRealTimers()
    vi.restoreAllMocks()
  })

  it('用响应的文件名下载，点击后移除链接', () => {
    saveFile({ data: new Blob(['x']), status: 200, fileName: '物料_1.xlsx' }, 'fallback.xlsx')
    expect(clicked).toEqual([{ href: 'blob:test', download: '物料_1.xlsx', attached: true }])
    expect(document.querySelector('a[download]')).toBeNull()
  })

  it('响应没有文件名时用默认名', () => {
    saveFile({ data: new Blob(['x']), status: 200 }, 'fallback.xlsx')
    expect(clicked[0]?.download).toBe('fallback.xlsx')
  })

  it('延后释放对象 URL（浏览器在点击后才异步读取）', () => {
    saveFile({ data: new Blob(['x']), status: 200 }, 'fallback.xlsx')
    expect(URL.revokeObjectURL).not.toHaveBeenCalled()
    vi.advanceTimersByTime(REVOKE_DELAY_MS)
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:test')
  })
})
