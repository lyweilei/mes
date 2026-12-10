import { describe, expect, it } from 'vitest'

import { createAppI18n } from './create-i18n'
import { loadBuiltinMessages, mergeLocaleModules } from './messages'

describe('mergeLocaleModules', () => {
  it('按语言合并各模块文件', () => {
    const merged = mergeLocaleModules({
      '../../locales/zh-CN/common.json': { 'common.action.save': 'S' },
      '../../locales/zh-CN/basedata.json': { default: { 'ui.basedata.material.title': 'M' } },
    })
    expect(merged).toEqual({
      'zh-CN': { 'common.action.save': 'S', 'ui.basedata.material.title': 'M' },
    })
  })

  it('不同文件重复定义同一个键时报错', () => {
    expect(() =>
      mergeLocaleModules({
        '../../locales/zh-CN/a.json': { 'common.x': '1' },
        '../../locales/zh-CN/b.json': { 'common.x': '2' },
      }),
    ).toThrow(/Duplicate resource key "common.x"/)
  })

  it('路径不符合 locales/<语言>/<模块>.json 时报错', () => {
    expect(() => mergeLocaleModules({ './foo.json': {} })).toThrow(/Unexpected locale file path/)
  })
})

describe('内置资源', () => {
  it('包含 zh-CN 且键符合命名规范', () => {
    const messages = loadBuiltinMessages()
    const zh = messages['zh-CN']
    expect(zh).toBeDefined()
    for (const key of Object.keys(zh ?? {})) {
      expect(key).toMatch(/^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$/)
    }
  })

  it('createAppI18n 能解析扁平点分键', () => {
    const i18n = createAppI18n()
    expect(i18n.global.t('common.page.not_found')).not.toBe('common.page.not_found')
  })
})
