import { createAppI18n } from '@mes/shared'
import { describe, expect, it } from 'vitest'

import { errorText } from './errors'

const i18n = createAppI18n()
const t = i18n.global.t

describe('errorText', () => {
  it('ProblemDetails 取资源键，带上参数与追踪号', () => {
    const problem = {
      status: 500,
      code: 'common.server.error',
      messageKey: 'error.common.server.error',
      traceId: 'trace-1',
    }
    expect(errorText(problem, t)).toBe(t('error.common.server.error', { traceId: 'trace-1' }))
  })

  it('错误参数代入文案', () => {
    const problem = {
      status: 422,
      code: 'common.code.duplicated',
      messageKey: 'error.common.code.duplicated',
      args: { code: 'M-001' },
      traceId: 'trace-2',
    }
    expect(errorText(problem, t)).toBe(t('error.common.code.duplicated', { code: 'M-001' }))
  })

  it('网络故障（fetch 抛 TypeError）提示检查网络', () => {
    expect(errorText(new TypeError('Failed to fetch'), t)).toBe(t('common.error.network'))
  })

  it('其他错误提示稍后再试', () => {
    expect(errorText(new Error('boom'), t)).toBe(t('common.error.unexpected'))
    expect(errorText({ status: 502 }, t)).toBe(t('common.error.unexpected'))
  })
})
