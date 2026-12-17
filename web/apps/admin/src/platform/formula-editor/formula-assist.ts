/** 公式编辑辅助：字段引用 / 函数名补全、函数悬停说明、保存前检查结果转诊断。 */
import type {
  Completion,
  CompletionContext,
  CompletionResult,
  CompletionSource,
} from '@codemirror/autocomplete'
import type { Diagnostic } from '@codemirror/lint'
import type { EditorState } from '@codemirror/state'
import { hoverTooltip, type Tooltip } from '@codemirror/view'

import { FORMULA_FUNCTIONS, functionDescriptionKey } from './formula-functions'

export interface FormulaField {
  /** 字段键，公式里写 `[键]`（含 `ext.编码`） */
  key: string
  /** 已翻译的显示名 */
  label: string
}

type Translate = (key: string) => string

/** 光标是否在双引号文本里（`""` 转义恰好使引号个数保持奇偶，所以数个数即可） */
function inString(state: EditorState, pos: number): boolean {
  const line = state.doc.lineAt(pos)
  const before = state.sliceDoc(line.from, pos)
  return (before.match(/"/g)?.length ?? 0) % 2 === 1
}

export function formulaCompletion(
  fields: () => readonly FormulaField[],
  t: Translate,
): CompletionSource {
  return (context: CompletionContext): CompletionResult | null => {
    if (inString(context.state, context.pos)) {
      return null
    }
    const ref = context.matchBefore(/\[[^[\]]*/)
    if (ref) {
      const closed = context.state.sliceDoc(context.pos, context.pos + 1) === ']'
      const options: Completion[] = fields().map((field) => ({
        label: field.key,
        detail: field.label,
        type: 'property',
        apply: closed ? field.key : `${field.key}]`,
      }))
      return { from: ref.from + 1, options, validFor: /^[^[\]]*$/ }
    }
    const word = context.matchBefore(/[A-Za-z_][A-Za-z0-9_]*/)
    if (!word || (word.from === word.to && !context.explicit)) {
      return null
    }
    return {
      from: word.from,
      options: FORMULA_FUNCTIONS.map((fn) => ({
        label: fn.name,
        detail: fn.signature,
        info: t(functionDescriptionKey(fn.name)),
        type: 'function',
        apply: `${fn.name}(`,
      })),
      validFor: /^[A-Za-z_][A-Za-z0-9_]*$/,
    }
  }
}

/** 鼠标悬停在函数名上时显示说明 */
export function formulaHover(t: Translate) {
  return hoverTooltip((view, pos): Tooltip | null => {
    const line = view.state.doc.lineAt(pos)
    const text = line.text
    const offset = pos - line.from
    for (const match of text.matchAll(/([A-Za-z_][A-Za-z0-9_]*)\s*\(/g)) {
      const start = match.index
      const end = start + (match[1] as string).length
      if (offset >= start && offset <= end) {
        const fn = FORMULA_FUNCTIONS.find(
          (item) => item.name === (match[1] as string).toUpperCase(),
        )
        if (!fn) {
          return null
        }
        return {
          pos: line.from + start,
          end: line.from + end,
          above: true,
          create() {
            const dom = document.createElement('div')
            dom.className = 'formula-hover'
            const signature = document.createElement('div')
            signature.className = 'formula-hover__signature'
            signature.textContent = fn.signature
            const description = document.createElement('div')
            description.textContent = t(functionDescriptionKey(fn.name))
            dom.append(signature, description)
            return { dom }
          },
        }
      }
    }
    return null
  })
}

/** 保存前检查失败的位置：语法错误带行列（从 1 起），其余覆盖整条公式 */
export function diagnosticFor(
  state: EditorState,
  message: string,
  args?: Record<string, unknown> | null,
): Diagnostic {
  const line = Number(args?.line)
  const column = Number(args?.column)
  if (Number.isInteger(line) && Number.isInteger(column) && line >= 1 && line <= state.doc.lines) {
    const info = state.doc.line(line)
    const from = Math.min(info.from + Math.max(column - 1, 0), info.to)
    return { from, to: Math.min(from + 1, state.doc.length) || from, severity: 'error', message }
  }
  return { from: 0, to: state.doc.length, severity: 'error', message }
}
