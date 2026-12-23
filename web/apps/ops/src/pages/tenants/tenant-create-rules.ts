import type { FormRules } from 'element-plus'

import { CREDIT_CODE_PATTERN, FACTORY_CODE_PATTERN, PHONE_PATTERN } from './tenant-display'

/** 开通租户表单的前端校验规则（最终以接口校验为准） */
export function createRules(t: (key: string) => string): FormRules {
  return {
    name: [{ required: true, trigger: 'blur', message: t('ui.ops.tenant.create.name_required') }],
    factoryCode: [
      {
        trigger: 'blur',
        validator: (_rule, value: string, callback) => {
          const code = value.trim()
          if (!code) {
            callback(new Error(t('ui.ops.tenant.create.factory_code_required')))
          } else if (!FACTORY_CODE_PATTERN.test(code.toUpperCase())) {
            callback(new Error(t('ui.ops.tenant.create.factory_code_invalid')))
          } else {
            callback()
          }
        },
      },
    ],
    factoryName: [
      { required: true, trigger: 'blur', message: t('ui.ops.tenant.create.factory_name_required') },
    ],
    creditCode: [
      {
        trigger: 'blur',
        validator: (_rule, value: string, callback) =>
          !value.trim() || CREDIT_CODE_PATTERN.test(value.trim())
            ? callback()
            : callback(new Error(t('ui.ops.tenant.create.credit_code_invalid'))),
      },
    ],
    adminPhone: [
      {
        trigger: 'blur',
        validator: (_rule, value: string, callback) =>
          PHONE_PATTERN.test(value.trim())
            ? callback()
            : callback(new Error(t('ui.auth.login.phone_invalid'))),
      },
    ],
    userLimit: [
      {
        trigger: 'change',
        validator: (_rule, value: number | null, callback) =>
          Number.isInteger(value) && (value ?? 0) >= 1
            ? callback()
            : callback(new Error(t('ui.ops.tenant.create.user_limit_invalid'))),
      },
    ],
    validUntil: [
      {
        required: true,
        trigger: 'change',
        message: t('ui.ops.tenant.create.valid_until_required'),
      },
    ],
  }
}
