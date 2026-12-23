import { isProblemDetails } from '@mes/api-client'

/** 登录相关接口失败时给用户看的文案：ProblemDetails 按资源键渲染，网络故障与其余错误给通用提示 */
export function loginErrorText(
  error: unknown,
  t: (key: string, args?: Record<string, unknown>) => string,
): string {
  if (isProblemDetails(error)) {
    return t(error.messageKey, { ...error.args, traceId: error.traceId })
  }
  return t(error instanceof TypeError ? 'common.error.network' : 'common.error.unexpected')
}
