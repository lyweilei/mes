import {
  AuthClient,
  BasedataClient,
  KernelClient,
  type IAuthClient,
  type IBasedataClient,
  type IKernelClient,
} from '@mes/api-client'

import type { HttpFetch } from '../http'

/** 生成的 API 客户端（每个后端标签一个），全部经会话的 `http` 发请求（ADR 0019 #1）；后台端与微信端共用 */
export interface ApiClients {
  auth: IAuthClient
  kernel: IKernelClient
  basedata: IBasedataClient
}

export function createApiClients(http: HttpFetch, baseUrl = ''): ApiClients {
  return {
    auth: new AuthClient(baseUrl, http),
    kernel: new KernelClient(baseUrl, http),
    basedata: new BasedataClient(baseUrl, http),
  }
}
