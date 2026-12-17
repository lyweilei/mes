import type { FileResponse } from '@mes/api-client'

/** 释放下载用的对象 URL 前等待的时间 */
export const REVOKE_DELAY_MS = 60_000

/**
 * 把接口返回的文件交给浏览器下载。文件名优先取响应的 Content-Disposition（生成的客户端已解析为 fileName），
 * 没有时用调用方给的默认名。
 */
export function saveFile(file: FileResponse, fallbackName: string): void {
  const url = URL.createObjectURL(file.data)
  try {
    const link = document.createElement('a')
    link.href = url
    link.download = file.fileName || fallbackName
    link.style.display = 'none'
    document.body.append(link)
    link.click()
    link.remove()
  } finally {
    // 浏览器在点击之后才异步读取 blob：立即释放会让下载丢失文件名（Chromium 退回为 "download"）甚至失败
    setTimeout(() => URL.revokeObjectURL(url), REVOKE_DELAY_MS)
  }
}

/** 打开短时效下载地址（由存储服务直接响应下载） */
export function openDownloadUrl(url: string, fileName: string): void {
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  link.style.display = 'none'
  document.body.append(link)
  link.click()
  link.remove()
}
