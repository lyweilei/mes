/** 支持的语言。当前只做简体中文（05 规范），新增语言时在此登记并补齐 locales/<语言>/ */
export const SUPPORTED_LOCALES = ['zh-CN'] as const
export type SupportedLocale = (typeof SUPPORTED_LOCALES)[number]
export const DEFAULT_LOCALE: SupportedLocale = 'zh-CN'

/** 扁平资源：键为完整的点分资源键，如 `common.action.save` */
export type FlatMessages = Record<string, string>

type LocaleModules = Record<string, FlatMessages | { default: FlatMessages }>

/**
 * 把 `locales/<语言>/<模块>.json` 合并为每种语言一份扁平资源。
 * 同一个键在两个文件中重复定义视为错误，避免模块之间互相覆盖。
 */
export function mergeLocaleModules(modules: LocaleModules): Record<string, FlatMessages> {
  const result: Record<string, FlatMessages> = {}
  for (const [path, mod] of Object.entries(modules)) {
    const match = /locales\/([^/]+)\/[^/]+\.json$/.exec(path)
    if (!match?.[1]) {
      throw new Error(`Unexpected locale file path: ${path}`)
    }
    const locale = match[1]
    const messages: FlatMessages = 'default' in mod ? (mod.default as FlatMessages) : mod
    const target = (result[locale] ??= {})
    for (const [key, value] of Object.entries(messages)) {
      if (key in target) {
        throw new Error(`Duplicate resource key "${key}" in ${path}`)
      }
      target[key] = value
    }
  }
  return result
}

/** 加载全部内置资源（Vite 构建时静态打包） */
export function loadBuiltinMessages(): Record<string, FlatMessages> {
  return mergeLocaleModules(
    import.meta.glob<FlatMessages>('../../locales/*/*.json', { eager: true, import: 'default' }),
  )
}
