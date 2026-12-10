import type { ProblemDetails } from './generated/client'

/**
 * 生成的客户端对声明过的错误状态码直接抛出响应体（ProblemDetails），而不是 Error 实例。
 * 用它收窄 catch 到的值，再按 code 分支（docs/standards/04、07 §5）。
 */
export function isProblemDetails(value: unknown): value is ProblemDetails {
  if (typeof value !== 'object' || value === null) {
    return false
  }

  const candidate = value as Partial<Record<keyof ProblemDetails, unknown>>
  return (
    typeof candidate.status === 'number' &&
    typeof candidate.code === 'string' &&
    typeof candidate.messageKey === 'string' &&
    typeof candidate.traceId === 'string'
  )
}
