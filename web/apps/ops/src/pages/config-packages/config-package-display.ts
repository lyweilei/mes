import type { JsonValue } from '@mes/shared'

export { formatDateTime } from '../accounts/account-display'

/** 配置包分区代码（与后端 ConfigSections 一致），顺序即展示顺序 */
export const CONFIG_SECTIONS = [
  'roles',
  'fields',
  'forms',
  'views',
  'numbering',
  'approval',
  'print',
  'notifications',
] as const

/** 差异状态对应的 el-tag 类型 */
export function diffTagType(status: string): 'success' | 'warning' | 'info' {
  switch (status) {
    case 'added':
      return 'success'
    case 'changed':
    case 'demoted':
      return 'warning'
    default:
      return 'info'
  }
}

/** 分区显示名：未登记的新分区回退为分区代码 */
export function sectionLabel(
  code: string,
  t: (key: string) => string,
  te: (key: string) => boolean,
): string {
  const key = `ui.ops.config_package.section.${code}`
  return te(key) ? t(key) : code
}

/** 提示文案：资源键存在则翻译，否则显示键本身（新增的提示不至于显示空白） */
export function warningText(
  key: string,
  t: (key: string) => string,
  te: (key: string) => boolean,
): string {
  return te(key) ? t(key) : key
}

/** 把包内容保存为浏览器下载的 JSON 文件 */
export function saveJsonFile(fileName: string, content: JsonValue): void {
  const blob = new Blob([JSON.stringify(content, null, 2)], { type: 'application/json' })
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  link.click()
  URL.revokeObjectURL(url)
}
