/**
 * 附件直传（FE-107，BE-109，ADR 0044 #3）：申请上传 → 浏览器直接 PUT 到对象存储 → 确认。
 * 文件不经过应用服务器；预签名地址属于对象存储，不能带我们的令牌，所以 PUT 用 XMLHttpRequest（可报进度）
 * 而不是会话的 `http`。大小与类型先在浏览器检查一遍（服务端申请时仍会校验）。
 */
import type { AttachmentDto, UploadTargetDto } from '@mes/api-client'
import type { JsonValue } from '@mes/shared'

import type { ApiClients } from '@/platform/api/api-clients'

export interface FileLimits {
  /** 允许的扩展名，如 `.pdf`；省略不在前端限制（以服务端对象配置为准） */
  accept?: readonly string[] | null
  maxSizeMb?: number | null
}

export interface FileProblem {
  messageKey: string
  args: Record<string, JsonValue>
}

const BYTES_PER_MB = 1024 * 1024
const IMAGE_EXTENSIONS = new Set(['.jpg', '.jpeg', '.png', '.gif', '.webp', '.bmp'])

/** 小写扩展名（含点）；没有扩展名返回空串 */
export function extensionOf(fileName: string): string {
  const dot = fileName.lastIndexOf('.')
  return dot < 0 ? '' : fileName.slice(dot).toLowerCase()
}

/** 光栅图片才能预览（ADR 0044 #5） */
export const isImageName = (fileName: string): boolean =>
  IMAGE_EXTENSIONS.has(extensionOf(fileName))

/** 上传前检查：类型与大小；通过返回 `null` */
export function checkFile(
  file: Pick<File, 'name' | 'size'>,
  limits: FileLimits,
): FileProblem | null {
  const extension = extensionOf(file.name)
  if (limits.accept && limits.accept.length > 0 && !limits.accept.includes(extension)) {
    return {
      messageKey: 'error.kernel.attachment.type_not_allowed',
      args: { ext: extension === '' ? file.name : extension },
    }
  }
  if (limits.maxSizeMb != null && file.size > limits.maxSizeMb * BYTES_PER_MB) {
    return { messageKey: 'error.kernel.attachment.too_large', args: { max: limits.maxSizeMb } }
  }
  return null
}

/** 向预签名地址发送文件；非 2xx 或网络错误时抛出 */
export function putToStorage(
  target: UploadTargetDto,
  file: Blob,
  onProgress?: (percent: number) => void,
): Promise<void> {
  return new Promise((resolve, reject) => {
    const request = new XMLHttpRequest()
    request.open(target.method || 'PUT', target.url)
    for (const [name, value] of Object.entries(target.headers)) {
      request.setRequestHeader(name, value)
    }
    request.upload.onprogress = (event) => {
      if (event.lengthComputable) {
        onProgress?.(Math.round((event.loaded / event.total) * 100))
      }
    }
    request.onload = () =>
      request.status >= 200 && request.status < 300
        ? resolve()
        : reject(new Error(`upload failed: ${request.status}`))
    request.onerror = () => reject(new Error('upload failed: network'))
    request.send(file)
  })
}

/** 完整上传一个文件，返回已确认（ready）的附件 */
export async function uploadAttachment(
  api: ApiClients,
  objectCode: string,
  file: File,
  onProgress?: (percent: number) => void,
): Promise<AttachmentDto> {
  const ticket = await api.kernel.requestAttachmentUpload({
    objectCode,
    fileName: file.name,
    contentType: file.type || 'application/octet-stream',
    size: file.size,
  })
  await putToStorage(ticket.upload, file, onProgress)
  return api.kernel.completeAttachmentUpload(ticket.id)
}

/** 取一次性下载地址并交给浏览器（5 分钟有效，ADR 0044 #5） */
export async function downloadAttachment(api: ApiClients, id: string): Promise<void> {
  const { url } = await api.kernel.getAttachmentDownloadUrl(id, false)
  const link = document.createElement('a')
  link.href = url
  link.rel = 'noopener'
  link.style.display = 'none'
  document.body.append(link)
  link.click()
  link.remove()
}

/** 图片预览用的内联地址 */
export async function previewUrl(api: ApiClients, id: string): Promise<string> {
  return (await api.kernel.getAttachmentDownloadUrl(id, true)).url
}
