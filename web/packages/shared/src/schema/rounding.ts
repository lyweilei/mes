import type { RoundingRule } from './types'

const DECIMAL = /^(-?)(\d+)(?:\.(\d+))?$/

/**
 * 数量舍入的前端镜像（契约 §3.5、ADR 0057 第 9 条）：只用于页面即时显示，以服务端内核舍入为准；
 * 两端共用 docs/contracts/samples/rounding-cases.json 保证结果一致。
 * 输入为十进制字符串，输出去掉末尾的 0（负零输出 "0"）；输入不合法时返回 null。
 */
export function roundQuantity(value: string, scale: number, rule: RoundingRule): string | null {
  const match = DECIMAL.exec(value.trim())
  if (!match || !Number.isInteger(scale) || scale < 0 || scale > 6) {
    return null
  }

  const [, sign = '', intPart = '', fracPart = ''] = match
  const kept = BigInt(intPart + fracPart.slice(0, scale).padEnd(scale, '0'))
  const rest = fracPart.slice(scale)
  const hasRemainder = /[1-9]/.test(rest)
  let roundAway: boolean
  switch (rule) {
    case 'half_up':
      roundAway = rest.length > 0 && rest[0]! >= '5'
      break
    case 'up':
      roundAway = hasRemainder
      break
    case 'down':
      roundAway = false
      break
    default:
      return null
  }

  const magnitude = roundAway ? kept + 1n : kept
  if (magnitude === 0n) {
    return '0'
  }

  const digits = magnitude.toString().padStart(scale + 1, '0')
  const int = digits.slice(0, digits.length - scale)
  const frac = digits.slice(digits.length - scale).replace(/0+$/, '')
  return `${sign}${int}${frac ? `.${frac}` : ''}`
}
