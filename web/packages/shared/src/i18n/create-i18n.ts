import { createI18n } from 'vue-i18n'

import { DEFAULT_LOCALE, loadBuiltinMessages, type SupportedLocale } from './messages'

/**
 * 各端统一的 i18n 实例工厂。
 * 资源文件使用扁平的点分键（05 规范），由 `flatJson` 展开为层级结构。
 */
export function createAppI18n(locale: SupportedLocale = DEFAULT_LOCALE) {
  return createI18n({
    legacy: false,
    locale,
    fallbackLocale: DEFAULT_LOCALE,
    flatJson: true,
    missingWarn: import.meta.env.DEV,
    fallbackWarn: false,
    messages: loadBuiltinMessages(),
  })
}

export type AppI18n = ReturnType<typeof createAppI18n>
