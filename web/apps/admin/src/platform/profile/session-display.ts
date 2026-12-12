/** 把 UserAgent 压缩成「浏览器 · 系统」，让用户能辨认是哪台设备（ADR 0046 #5）；认不出的返回 `null` */
export function describeUserAgent(
  userAgent: string | null | undefined,
  wechatLabel = 'WeChat',
): string | null {
  if (!userAgent) {
    return null
  }
  // 顺序有讲究：Edge / Chrome 的 UA 里也有 Safari，微信内置浏览器带 Chrome 字样
  const browsers: [RegExp, string][] = [
    [/MicroMessenger/i, wechatLabel],
    [/Edg\//, 'Edge'],
    [/Firefox\//, 'Firefox'],
    [/Chrome\//, 'Chrome'],
    [/Safari\//, 'Safari'],
  ]
  const systems: [RegExp, string][] = [
    [/Windows/i, 'Windows'],
    [/Android/i, 'Android'],
    [/iPhone|iPad|iOS/i, 'iOS'],
    [/Mac OS X|Macintosh/i, 'macOS'],
    [/Linux/i, 'Linux'],
  ]
  const browser = browsers.find(([pattern]) => pattern.test(userAgent))?.[1]
  const system = systems.find(([pattern]) => pattern.test(userAgent))?.[1]
  const parts = [browser, system].filter((part): part is string => part !== undefined)
  return parts.length > 0 ? parts.join(' · ') : null
}
