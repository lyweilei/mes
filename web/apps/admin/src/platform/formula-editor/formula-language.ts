/**
 * 公式语法高亮（语法见 ADR 0060 #3）：字段引用 `[键]`、双引号文本（`""` 为转义引号）、数字、TRUE / FALSE、
 * 函数名（后跟 `(`）、运算符。只做着色，语法与类型的正误以服务端检查为准。
 */
import {
  HighlightStyle,
  StreamLanguage,
  syntaxHighlighting,
  type StreamParser,
} from '@codemirror/language'
import type { Extension } from '@codemirror/state'
import { tags } from '@lezer/highlight'

const parser: StreamParser<unknown> = {
  name: 'formula',
  token(stream) {
    if (stream.eatSpace()) {
      return null
    }
    if (stream.match('[')) {
      stream.eatWhile((ch) => ch !== ']')
      stream.eat(']')
      return 'propertyName'
    }
    if (stream.match('"')) {
      for (;;) {
        stream.eatWhile((ch) => ch !== '"')
        if (!stream.eat('"')) {
          break
        }
        if (!stream.eat('"')) {
          break
        }
      }
      return 'string'
    }
    if (stream.match(/^\d+(\.\d+)?/)) {
      return 'number'
    }
    if (stream.match(/^[A-Za-z_][A-Za-z0-9_]*/)) {
      const word = (stream.current() as string).toUpperCase()
      if (word === 'TRUE' || word === 'FALSE') {
        return 'atom'
      }
      return stream.match(/^\s*\(/, false) ? 'keyword' : null
    }
    if (stream.match(/^(<=|>=|<>|!=|[=<>&+\-*/%])/)) {
      return 'operator'
    }
    stream.next()
    return null
  },
}

const highlight = HighlightStyle.define([
  { tag: tags.keyword, color: 'var(--el-color-primary)', fontWeight: '600' },
  { tag: tags.propertyName, color: 'var(--el-color-success)' },
  { tag: tags.string, color: 'var(--el-color-warning)' },
  { tag: tags.number, color: 'var(--el-color-danger)' },
  { tag: tags.atom, color: 'var(--el-color-info)', fontWeight: '600' },
  { tag: tags.operator, color: 'var(--el-text-color-secondary)' },
])

export const formulaLanguage: Extension = [
  StreamLanguage.define(parser),
  syntaxHighlighting(highlight),
]
