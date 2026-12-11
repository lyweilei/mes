import {
  AuthClient,
  BasedataClient,
  KernelClient,
  type IAuthClient,
  type IBasedataClient,
  type IKernelClient,
} from '@mes/api-client'
import type { HttpFetch } from '@mes/shared'
import { inject, type InjectionKey } from 'vue'

/** 生成的 API 客户端（每个后端标签一个），全部经会话的 `http` 发请求（ADR 0019 #1） */
export interface ApiClients {
  auth: IAuthClient
  kernel: IKernelClient
  basedata: IBasedataClient
}

export const API_CLIENTS: InjectionKey<ApiClients> = Symbol('api-clients')

export function createApiClients(http: HttpFetch, baseUrl = ''): ApiClients {
  return {
    auth: new AuthClient(baseUrl, http),
    kernel: new KernelClient(baseUrl, http),
    basedata: new BasedataClient(baseUrl, http),
  }
}

export function useApi(): ApiClients {
  const clients = inject(API_CLIENTS)
  if (!clients) {
    throw new Error('API clients are not provided, provide API_CLIENTS in the app entry')
  }
  return clients
}
