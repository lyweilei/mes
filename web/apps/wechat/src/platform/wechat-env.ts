/**
 * 运行环境判断（07 §9）：微信车间端只在微信内置浏览器运行，其他环境显示「请在微信中打开」。
 * 开发环境放行，便于在桌面浏览器里调试。
 */
export function isWeChatBrowser(userAgent: string = navigator.userAgent): boolean {
  return /MicroMessenger/i.test(userAgent)
}

export function isEnvironmentAllowed(
  userAgent: string = navigator.userAgent,
  dev: boolean = import.meta.env.DEV,
): boolean {
  return dev || isWeChatBrowser(userAgent)
}
