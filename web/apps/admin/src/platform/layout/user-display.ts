/** 手机号中间四位打码显示，如 138****8000；不是 11 位时原样返回 */
export function maskPhone(phone: string): string {
  return phone.replace(/^(\d{3})\d{4}(\d{4})$/, '$1****$2')
}
