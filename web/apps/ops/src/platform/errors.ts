import { isProblemDetails } from '@mes/api-client'
import type { JsonValue } from '@mes/shared'

type Translate = (key: string, args?: Record<string, JsonValue>) => string

/**
 * 接口失败的提示文案（04 规范 §3：前端只按错误码分支、文案取 messageKey）。
 * ProblemDetails 取其资源键并带上追踪号；fetch 的网络故障是 TypeError；其余统一提示稍后再试。
 */
export function errorText(error: unknown, t: Translate): string {
  if (isProblemDetails(error)) {
    return t(error.messageKey, { ...(error.args ?? {}), traceId: error.traceId } as Record<
      string,
      JsonValue
    >)
  }
  return t(error instanceof TypeError ? 'common.error.network' : 'common.error.unexpected')
}
