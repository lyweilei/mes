import { readdirSync, readFileSync } from 'node:fs'
import { basename, join } from 'node:path'

import { baseCompile } from '@intlify/message-compiler'
import { describe, expect, it } from 'vitest'

// 资源文件约定见 docs/standards/05：locales/<语言>/<模块>.json，扁平点分键，按键排序
const LOCALES_DIR = join(import.meta.dirname, '../../locales')
const KEY_PATTERN = /^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$/
const COMMON_CATEGORIES = new Set(['common', 'validation'])

const files = readdirSync(LOCALES_DIR).flatMap((locale) =>
  readdirSync(join(LOCALES_DIR, locale))
    .filter((f) => f.endsWith('.json'))
    .map((f) => ({ locale, module: basename(f, '.json'), path: join(LOCALES_DIR, locale, f) })),
)

describe.each(files)('$locale/$module.json', ({ module, path }) => {
  const raw = readFileSync(path, 'utf8')
  const messages = JSON.parse(raw) as Record<string, unknown>
  const keys = Object.keys(messages)

  it('是扁平的字符串映射', () => {
    for (const value of Object.values(messages)) {
      expect(typeof value).toBe('string')
    }
  })

  it('键符合命名规范', () => {
    for (const key of keys) {
      expect(key).toMatch(KEY_PATTERN)
    }
  })

  it('键按字母顺序排列', () => {
    expect(keys).toEqual([...keys].sort())
  })

  it('键归属于本文件对应的模块', () => {
    for (const key of keys) {
      const [category, owner] = key.split('.')
      // error.<模块>.*：错误码第一段即归属模块；common 的错误文案（error.common.*）放 common.json
      const belongs =
        module === 'common'
          ? COMMON_CATEGORIES.has(category ?? '') || (category === 'error' && owner === 'common')
          : owner === module
      expect(belongs, `${key} 不应放在 ${module}.json`).toBe(true)
    }
  })

  it('只使用具名占位符', () => {
    for (const [key, value] of Object.entries(messages)) {
      expect(String(value), key).not.toMatch(/\{\s*\d+\s*\}/)
    }
  })

  it('消息语法可被 vue-i18n 编译', () => {
    for (const [key, value] of Object.entries(messages)) {
      const errors: string[] = []
      baseCompile(String(value), { onError: (e) => errors.push(e.message) })
      expect(errors, key).toEqual([])
    }
  })
})
