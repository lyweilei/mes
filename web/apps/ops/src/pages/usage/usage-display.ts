const UNITS = ['B', 'KB', 'MB', 'GB', 'TB'] as const

/** 字节数显示为带单位的容量（1024 进制），小于 1 KB 显示整数字节，其余保留两位小数 */
export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) {
    return '0 B'
  }
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < UNITS.length - 1) {
    value /= 1024
    unit++
  }
  return unit === 0 ? `${value} B` : `${value.toFixed(2)} ${UNITS[unit]}`
}

const pad = (n: number) => String(n).padStart(2, '0')

/** 本地日期的 `yyyy-MM-dd` */
export function formatDate(date: Date): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`
}

/** 以 `to` 为结束日、向前共 `days` 天（含两端）的日期区间，默认即最近 30 天 */
export function lastDaysRange(to: Date, days = 30): [string, string] {
  const from = new Date(to.getFullYear(), to.getMonth(), to.getDate() - (days - 1))
  return [formatDate(from), formatDate(to)]
}

/** 序列各点相对最大值的百分比（0–100）；全为 0 时都是 0 */
export function barPercents(values: readonly number[]): number[] {
  const max = Math.max(0, ...values)
  return values.map((v) => (max === 0 ? 0 : Math.round((v / max) * 100)))
}
