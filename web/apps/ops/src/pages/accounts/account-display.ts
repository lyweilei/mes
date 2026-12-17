/** 运营角色（ADR 0073 #1）；新增账号时可选 */
export const OPERATOR_ROLES = ['operator', 'super_admin'] as const

/** 中国大陆手机号（与后端 PhoneNumber 一致） */
export const PHONE_PATTERN = /^1\d{10}$/

/** 手机号中间四位打码显示，如 138****8000；不是 11 位时原样返回 */
export function maskPhone(phone: string): string {
  return phone.replace(/^(\d{3})\d{4}(\d{4})$/, '$1****$2')
}

/** 时间显示为本地 `yyyy-MM-dd HH:mm`；无法解析时原样返回 */
export function formatDateTime(value: string): string {
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) {
    return value
  }
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}`
}
