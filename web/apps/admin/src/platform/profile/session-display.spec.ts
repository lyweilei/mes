import { describe, expect, it } from 'vitest'

import { describeUserAgent } from './session-display'

describe('describeUserAgent', () => {
  it.each([
    [
      'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36',
      'Chrome · Windows',
    ],
    [
      'Mozilla/5.0 (Windows NT 10.0) AppleWebKit/537.36 Chrome/120.0 Safari/537.36 Edg/120.0',
      'Edge · Windows',
    ],
    [
      'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605 Version/17.0 Safari/604',
      'Safari · iOS',
    ],
    [
      'Mozilla/5.0 (Linux; Android 14) AppleWebKit/537 Chrome/120 Mobile Safari/537 MicroMessenger/8.0',
      '微信 · Android',
    ],
  ])('%s', (ua, expected) => {
    expect(describeUserAgent(ua, '微信')).toBe(expected)
  })

  it('空或认不出返回 null', () => {
    expect(describeUserAgent(null)).toBeNull()
    expect(describeUserAgent('curl/8.0')).toBeNull()
  })
})
