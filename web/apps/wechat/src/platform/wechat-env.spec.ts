import { describe, expect, it } from 'vitest'

import { isEnvironmentAllowed, isWeChatBrowser } from './wechat-env'

const WECHAT_UA = 'Mozilla/5.0 (Linux; Android 14) AppleWebKit/537 Chrome/120 MicroMessenger/8.0.47'
const CHROME_UA = 'Mozilla/5.0 (Windows NT 10.0) AppleWebKit/537 Chrome/120 Safari/537'

describe('wechat-env', () => {
  it('按 UserAgent 识别微信内置浏览器', () => {
    expect(isWeChatBrowser(WECHAT_UA)).toBe(true)
    expect(isWeChatBrowser(CHROME_UA)).toBe(false)
  })

  it('非微信环境只在开发时放行', () => {
    expect(isEnvironmentAllowed(CHROME_UA, false)).toBe(false)
    expect(isEnvironmentAllowed(CHROME_UA, true)).toBe(true)
    expect(isEnvironmentAllowed(WECHAT_UA, false)).toBe(true)
  })
})
