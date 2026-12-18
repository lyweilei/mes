import {
  AuthClient,
  createLookup,
  type Lookup,
  BasedataClient,
  SampleClient,
  KernelClient,
  type IAuthClient,
  type IBasedataClient,
  type ISampleClient,
  type IKernelClient,
  OpsAccountsClient,
  OpsAuthClient,
  OpsAuditLogsClient,
  OpsTenantsClient,
  type IOpsTenantsClient,
  type IOpsAccountsClient,
  type IOpsAuthClient,
  type IOpsAuditLogsClient,
} from '@mes/api-client'

import type { HttpFetch } from '../http'

/** 生成的 API 客户端（每个后端标签一个），全部经会话的 `http` 发请求（ADR 0019 #1）；后台端与微信端共用 */
export interface ApiClients {
  auth: IAuthClient
  kernel: IKernelClient
  basedata: IBasedataClient
  sample: ISampleClient
  /** 引用候选查询（契约 §3.4）：按 Schema 给出的 lookupUrl 请求，不用逐个接口写映射 */
  lookup: Lookup
}

export function createApiClients(http: HttpFetch, baseUrl = ''): ApiClients {
  return {
    auth: new AuthClient(baseUrl, http),
    kernel: new KernelClient(baseUrl, http),
    basedata: new BasedataClient(baseUrl, http),
    sample: new SampleClient(baseUrl, http),
    lookup: createLookup(http, baseUrl),
  }
}

/** 运营后台用到的客户端（FE-401）：独立入口 `/ops-api`，登录会话与租户端分开 */
export interface OpsApiClients {
  auth: IOpsAuthClient
  accounts: IOpsAccountsClient
  auditLogs: IOpsAuditLogsClient
  tenants: IOpsTenantsClient
}

export function createOpsApiClients(http: HttpFetch, baseUrl = ''): OpsApiClients {
  return {
    auth: new OpsAuthClient(baseUrl, http),
    accounts: new OpsAccountsClient(baseUrl, http),
    auditLogs: new OpsAuditLogsClient(baseUrl, http),
    tenants: new OpsTenantsClient(baseUrl, http),
  }
}
