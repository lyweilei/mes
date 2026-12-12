import type { ApiClients } from '@mes/shared'
import { inject, type InjectionKey } from 'vue'

// 客户端集合与工厂在 @mes/shared（后台端与微信端共用，FE-009），这里保留原导入路径
export { createApiClients, type ApiClients } from '@mes/shared'

export const API_CLIENTS: InjectionKey<ApiClients> = Symbol('api-clients')

export function useApi(): ApiClients {
  const clients = inject(API_CLIENTS)
  if (!clients) {
    throw new Error('API clients are not provided, provide API_CLIENTS in the app entry')
  }
  return clients
}
