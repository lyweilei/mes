import type { TenantListItemDto } from '@mes/api-client'

export { formatDateTime, maskPhone, PHONE_PATTERN } from '../accounts/account-display'

/** 租户类型 */
export const TENANT_KINDS = ['formal', 'trial'] as const

/** 统一社会信用代码（18 位，与后端校验一致） */
export const CREDIT_CODE_PATTERN = /^[0-9A-Z]{18}$/

/** 工厂代码（大写字母、数字、下划线、连字符，2~32 位，与后端校验一致；输入先转大写再校验） */
export const FACTORY_CODE_PATTERN = /^[0-9A-Z_-]{2,32}$/

/** 营业执照：允许的扩展名与大小上限（与后端一致，最终以接口校验为准） */
export const LICENSE_ACCEPT = /\.(jpe?g|png|pdf)$/i
export const LICENSE_MAX_BYTES = 10 * 1024 * 1024

/** 购买用户数上限（与后端 MaxUserLimit 对应的界面提示值，最终以接口校验为准） */
export const USER_LIMIT_MIN = 1

/** 租户当前所处的有效期阶段 */
export type TenantPhase = 'valid' | 'grace' | 'expired' | 'disabled'

/**
 * 租户阶段：停用 → disabled；有效期内 → valid；过了有效期但在宽限期内 → grace；
 * 宽限期也过了（尚未被自动停用）→ expired。
 */
export function tenantPhase(
  tenant: Pick<TenantListItemDto, 'status' | 'validUntil' | 'graceEndsAt'>,
  now: Date,
): TenantPhase {
  if (tenant.status !== 'active') {
    return 'disabled'
  }
  if (now.getTime() <= new Date(tenant.validUntil).getTime()) {
    return 'valid'
  }
  return now.getTime() <= new Date(tenant.graceEndsAt).getTime() ? 'grace' : 'expired'
}

/** 阶段对应的 el-tag 类型 */
export function phaseTagType(phase: TenantPhase): 'success' | 'warning' | 'danger' | 'info' {
  switch (phase) {
    case 'valid':
      return 'success'
    case 'grace':
      return 'warning'
    case 'expired':
      return 'danger'
    default:
      return 'info'
  }
}

/** 开通步骤的显示名：`module:<code>` → 模块名，其余为固定步骤 */
export function stepModuleCode(key: string): string | null {
  return key.startsWith('module:') ? key.slice('module:'.length) : null
}

/** 模块显示名：有资源键用资源键，未登记的新模块回退为模块代码 */
export function moduleLabel(
  code: string,
  t: (key: string) => string,
  te: (key: string) => boolean,
): string {
  const key = `ui.ops.tenant.module.${code}`
  return te(key) ? t(key) : code
}
