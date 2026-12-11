import { isProblemDetails } from '@mes/api-client'
import type { JsonValue } from '@mes/shared'
import { ElMessage } from 'element-plus'

type Translate = (key: string, args?: Record<string, JsonValue>) => string

/**
 * 接口失败的提示文案（04 规范 §3：前端只按错误码分支、文案取 messageKey）。
 * 生成的客户端把错误响应原样抛出：ProblemDetails 取其资源键并带上追踪号；
 * fetch 的网络故障是 TypeError；其余（网关异常、非 JSON 响应）统一提示稍后再试。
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

/** 以消息条提示接口失败 */
export function notifyError(error: unknown, t: Translate): void {
  ElMessage.error(errorText(error, t))
}
