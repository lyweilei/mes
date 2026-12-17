import { CompletionContext } from '@codemirror/autocomplete'
import { EditorState } from '@codemirror/state'
import { createAppI18n } from '@mes/shared'
import { describe, expect, it } from 'vitest'

import { diagnosticFor, formulaCompletion } from './formula-assist'
import { FORMULA_FUNCTIONS, functionDescriptionKey } from './formula-functions'

const t = createAppI18n().global.t as (key: string) => string
const fields = [
  { key: 'qty', label: 'Qty' },
  { key: 'ext.color', label: 'Color' },
]
const source = formulaCompletion(() => fields, t)

/** 光标在 `doc` 末尾（`|` 标出的位置）时的补全结果 */
function complete(doc: string, explicit = false) {
  const pos = doc.indexOf('|')
  const text = doc.replace('|', '')
  const state = EditorState.create({ doc: text })
  return source(new CompletionContext(state, pos, explicit)) as ReturnType<typeof source>
}

describe('函数清单', () => {
  it('每个函数都有说明文案', () => {
    for (const fn of FORMULA_FUNCTIONS) {
      const key = functionDescriptionKey(fn.name)
      expect(t(key), key).not.toBe(key)
    }
  })

  it('按函数名排序且不重复', () => {
    const names = FORMULA_FUNCTIONS.map((fn) => fn.name)
    expect(names).toEqual([...new Set(names)].sort())
  })
})

describe('补全', () => {
  it('输入 [ 后补全字段键，补上右括号', async () => {
    const result = (await complete('[q|'))!
    expect(result.from).toBe(1)
    expect(result.options.map((o) => [o.label, o.apply, o.detail])).toEqual([
      ['qty', 'qty]', 'Qty'],
      ['ext.color', 'ext.color]', 'Color'],
    ])
  })

  it('右括号已存在时不重复补', async () => {
    const result = (await complete('[q|]'))!
    expect(result.options[0]?.apply).toBe('qty')
  })

  it('输入字母补全函数名，带签名与说明', async () => {
    const result = (await complete('RO|'))!
    expect(result.from).toBe(0)
    const round = result.options.find((o) => o.label === 'ROUND')!
    expect(round.detail).toBe('ROUND(number, scale)')
    expect(round.apply).toBe('ROUND(')
  })

  it('双引号文本里不补全；没有输入且非显式触发不补全', async () => {
    expect(await complete('"RO|')).toBeNull()
    expect(await complete('1 + |')).toBeNull()
    expect(await complete('1 + |', true)).toBeNull()
  })
})

describe('diagnosticFor', () => {
  const state = EditorState.create({ doc: 'IF(1,\n2' })

  it('语法错误按行列定位（从 1 起）', () => {
    expect(diagnosticFor(state, 'x', { line: 2, column: 1 })).toMatchObject({
      from: 6,
      to: 7,
      severity: 'error',
    })
  })

  it('没有位置信息或位置越界时覆盖整条公式', () => {
    expect(diagnosticFor(state, 'x')).toMatchObject({ from: 0, to: 7 })
    expect(diagnosticFor(state, 'x', { line: 9, column: 1 })).toMatchObject({ from: 0, to: 7 })
  })
})
