import { afterEach, describe, expect, it, vi } from 'vitest'

import type { ApiClients } from '@/platform/api/api-clients'

import {
  checkFile,
  extensionOf,
  isImageName,
  putToStorage,
  uploadAttachment,
} from './attachment-upload'

class FakeXhr {
  static last: FakeXhr
  headers: Record<string, string> = {}
  status = 200
  method = ''
  url = ''
  body: unknown
  upload: {
    onprogress?: (e: { lengthComputable: boolean; loaded: number; total: number }) => void
  } = {}
  onload?: () => void
  onerror?: () => void
  constructor() {
    FakeXhr.last = this
  }
  open(method: string, url: string) {
    this.method = method
    this.url = url
  }
  setRequestHeader(name: string, value: string) {
    this.headers[name] = value
  }
  send(body: unknown) {
    this.body = body
    this.upload.onprogress?.({ lengthComputable: true, loaded: 1, total: 2 })
    queueMicrotask(() => this.onload?.())
  }
}

afterEach(() => vi.unstubAllGlobals())

describe('attachment-upload', () => {
  it('扩展名取小写含点，图片只认光栅格式', () => {
    expect(extensionOf('图纸.PDF')).toBe('.pdf')
    expect(extensionOf('noext')).toBe('')
    expect(isImageName('a.PNG')).toBe(true)
    expect(isImageName('a.svg')).toBe(false)
  })

  it('上传前检查类型与大小', () => {
    const file = { name: 'a.exe', size: 10 }
    expect(checkFile(file, { accept: ['.pdf'] })).toEqual({
      messageKey: 'error.kernel.attachment.type_not_allowed',
      args: { ext: '.exe' },
    })
    expect(checkFile({ name: 'a.pdf', size: 3 * 1024 * 1024 }, { maxSizeMb: 2 })).toEqual({
      messageKey: 'error.kernel.attachment.too_large',
      args: { max: 2 },
    })
    expect(checkFile({ name: 'a.pdf', size: 1 }, { accept: ['.pdf'], maxSizeMb: 2 })).toBeNull()
    expect(checkFile(file, {})).toBeNull()
  })

  it('直传：按签名的方法与头 PUT，报进度；失败时抛出', async () => {
    vi.stubGlobal('XMLHttpRequest', FakeXhr)
    const progress = vi.fn()
    await putToStorage(
      {
        url: 'https://s3/x',
        method: 'PUT',
        headers: { 'Content-Type': 'application/pdf' },
        expiresAt: '',
      },
      new Blob(['x']),
      progress,
    )
    expect(FakeXhr.last.method).toBe('PUT')
    expect(FakeXhr.last.headers['Content-Type']).toBe('application/pdf')
    expect(progress).toHaveBeenCalledWith(50)
    FakeXhr.prototype.send = function (this: FakeXhr) {
      this.status = 403
      queueMicrotask(() => this.onload?.())
    }
    await expect(
      putToStorage({ url: 'u', method: 'PUT', headers: {}, expiresAt: '' }, new Blob()),
    ).rejects.toThrow('403')
  })

  it('完整流程：申请 → 直传 → 确认', async () => {
    vi.stubGlobal('XMLHttpRequest', FakeXhr)
    FakeXhr.prototype.send = function (this: FakeXhr) {
      queueMicrotask(() => this.onload?.())
    }
    const api = {
      kernel: {
        requestAttachmentUpload: vi.fn(() =>
          Promise.resolve({
            id: 'a1',
            upload: { url: 'u', method: 'PUT', headers: {}, expiresAt: '' },
          }),
        ),
        completeAttachmentUpload: vi.fn(() => Promise.resolve({ id: 'a1', fileName: 'x.pdf' })),
      },
    } as unknown as ApiClients
    const file = new File(['abc'], 'x.pdf', { type: 'application/pdf' })
    const saved = await uploadAttachment(api, 'basedata.material', file)
    expect(api.kernel.requestAttachmentUpload).toHaveBeenCalledWith({
      objectCode: 'basedata.material',
      fileName: 'x.pdf',
      contentType: 'application/pdf',
      size: 3,
    })
    expect(api.kernel.completeAttachmentUpload).toHaveBeenCalledWith('a1')
    expect(saved.id).toBe('a1')
  })
})
