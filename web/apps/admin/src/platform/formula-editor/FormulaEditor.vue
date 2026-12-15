<script setup lang="ts">
import { autocompletion, closeBrackets, completionKeymap } from '@codemirror/autocomplete'
import { defaultKeymap, history, historyKeymap } from '@codemirror/commands'
import { bracketMatching } from '@codemirror/language'
import { linter, lintGutter, setDiagnostics, type Diagnostic } from '@codemirror/lint'
import { EditorState } from '@codemirror/state'
import { EditorView, keymap, placeholder as placeholderExtension } from '@codemirror/view'
import { isProblemDetails } from '@mes/api-client'
import { onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { errorText, notifyError } from '@/platform/api/errors'

import { diagnosticFor, formulaCompletion, formulaHover, type FormulaField } from './formula-assist'
import { FORMULA_FUNCTIONS, functionDescriptionKey } from './formula-functions'
import { formulaLanguage } from './formula-language'

/**
 * 公式编辑器（FE-202，F-K06，CodeMirror 6）：字段引用补全、语法高亮、函数说明；
 * 公式只在服务端解析与求值，所以「保存前校验」交给调用方注入的 `checker`——通过则正常返回，
 * 不通过则抛出后端的 ProblemDetails（`kernel.formula.*` 错误码），编辑器把它显示成行内提示。
 * 调用方在保存前 `await editor.validate()`，返回 false 就不要提交。
 */
const props = defineProps<{
  /** 公式文本 */
  modelValue: string
  /** 可引用的字段 */
  fields: readonly FormulaField[]
  /** 保存前检查（见上）；不传则只做高亮与补全 */
  checker?: (expression: string) => Promise<unknown>
  readonly?: boolean
  placeholder?: string
}>()
const emit = defineEmits<{ 'update:modelValue': [value: string] }>()

const { t } = useI18n()
const host = useTemplateRef<HTMLDivElement>('host')
const status = ref<'idle' | 'checking' | 'ok' | 'failed'>('idle')
const message = ref('')
let view: EditorView | null = null
/** 只采用最后一次检查的结果 */
let sequence = 0

/** 检查结果：`completed` 为 false 表示检查没能完成（网络等非业务错误），不能当作通过 */
interface CheckOutcome {
  diagnostics: Diagnostic[]
  completed: boolean
}

async function check(state: EditorState): Promise<CheckOutcome> {
  const expression = state.doc.toString()
  const current = ++sequence
  if (!props.checker || expression.trim() === '') {
    status.value = 'idle'
    message.value = ''
    return { diagnostics: [], completed: true }
  }
  status.value = 'checking'
  try {
    await props.checker(expression)
    if (current === sequence) {
      status.value = 'ok'
      message.value = ''
    }
    return { diagnostics: [], completed: true }
  } catch (error) {
    if (!isProblemDetails(error)) {
      notifyError(error, t)
      if (current === sequence) {
        status.value = 'idle'
      }
      return { diagnostics: [], completed: false }
    }
    const text = errorText(error, t)
    if (current === sequence) {
      status.value = 'failed'
      message.value = text
    }
    return {
      diagnostics: [diagnosticFor(state, text, error.args as Record<string, unknown> | undefined)],
      completed: true,
    }
  }
}

onMounted(() => {
  view = new EditorView({
    parent: host.value as HTMLElement,
    state: EditorState.create({
      doc: props.modelValue,
      extensions: [
        history(),
        bracketMatching(),
        closeBrackets(),
        EditorView.lineWrapping,
        formulaLanguage,
        autocompletion({
          override: [
            formulaCompletion(
              () => props.fields,
              (key) => t(key),
            ),
          ],
          icons: false,
        }),
        formulaHover((key) => t(key)),
        linter(async (editor) => (await check(editor.state)).diagnostics, { delay: 800 }),
        lintGutter(),
        keymap.of([...completionKeymap, ...historyKeymap, ...defaultKeymap]),
        placeholderExtension(props.placeholder ?? ''),
        EditorState.readOnly.of(props.readonly === true),
        EditorView.editable.of(props.readonly !== true),
        EditorView.updateListener.of((update) => {
          if (update.docChanged) {
            emit('update:modelValue', update.state.doc.toString())
          }
        }),
      ],
    }),
  })
})

onBeforeUnmount(() => {
  sequence += 1
  view?.destroy()
  view = null
})

// 外部改了值（重置、重新加载）时同步到编辑器；自己输入引起的变化值相同，不会回写
watch(
  () => props.modelValue,
  (value) => {
    if (view && value !== view.state.doc.toString()) {
      view.dispatch({ changes: { from: 0, to: view.state.doc.length, insert: value } })
    }
  },
)

/** 在光标处插入函数调用或字段引用 */
function insert(text: string, cursorBack = 0): void {
  if (!view || props.readonly) {
    return
  }
  const { from, to } = view.state.selection.main
  view.dispatch({
    changes: { from, to, insert: text },
    selection: { anchor: from + text.length - cursorBack },
  })
  view.focus()
}

/** 保存前校验：在编辑器里标出错误，返回公式是否通过（检查没能完成算不通过；没有 `checker` 或公式为空时视为通过） */
async function validate(): Promise<boolean> {
  if (!view) {
    return true
  }
  const checked = view.state.doc.toString()
  const { diagnostics, completed } = await check(view.state)
  // 检查期间公式又被改了：结果属于旧文本，不能代表现在的公式，按未通过处理（调用方再校验一次）
  if (!view || view.state.doc.toString() !== checked) {
    return false
  }
  view.dispatch(setDiagnostics(view.state, diagnostics))
  return completed && diagnostics.length === 0
}

defineExpose({ validate, insert })
</script>

<template>
  <div class="formula-editor">
    <div ref="host" class="formula-editor__input" :class="{ 'is-readonly': readonly }" />
    <div class="formula-editor__status" :class="`is-${status}`" role="status">
      <template v-if="status === 'checking'">{{ t('ui.kernel.formula.checking') }}</template>
      <template v-else-if="status === 'ok'">{{ t('ui.kernel.formula.check_ok') }}</template>
      <template v-else-if="status === 'failed'">{{ message }}</template>
    </div>
    <el-collapse v-if="!readonly" class="formula-editor__help">
      <el-collapse-item :title="t('ui.kernel.formula.functions')" name="functions">
        <ul class="formula-editor__list">
          <li v-for="fn in FORMULA_FUNCTIONS" :key="fn.name" class="formula-editor__item">
            <el-button link type="primary" @click="insert(`${fn.name}()`, 1)">
              {{ fn.signature }}
            </el-button>
            <span class="formula-editor__desc">{{ t(functionDescriptionKey(fn.name)) }}</span>
          </li>
        </ul>
      </el-collapse-item>
      <el-collapse-item
        v-if="fields.length > 0"
        :title="t('ui.kernel.formula.fields')"
        name="fields"
      >
        <el-button
          v-for="field in fields"
          :key="field.key"
          size="small"
          class="formula-editor__field"
          @click="insert(`[${field.key}]`)"
        >
          {{ field.label }}
        </el-button>
      </el-collapse-item>
    </el-collapse>
  </div>
</template>

<style scoped>
.formula-editor {
  width: 100%;
}

.formula-editor__input {
  min-height: 80px;
  border: 1px solid var(--el-border-color);
  border-radius: var(--el-border-radius-base);
  background: var(--el-fill-color-blank);
  font-family: var(--el-font-family-mono, monospace);
}

.formula-editor__input:focus-within {
  border-color: var(--el-color-primary);
}

.formula-editor__input.is-readonly {
  background: var(--el-fill-color-light);
}

.formula-editor__input :deep(.cm-editor) {
  min-height: 80px;
  outline: none;
}

.formula-editor__status {
  min-height: 20px;
  font-size: var(--el-font-size-small);
}

.formula-editor__status.is-ok {
  color: var(--el-color-success);
}

.formula-editor__status.is-failed {
  color: var(--el-color-danger);
}

.formula-editor__status.is-checking {
  color: var(--el-text-color-secondary);
}

.formula-editor__list {
  max-height: 240px;
  margin: 0;
  padding: 0;
  overflow: auto;
  list-style: none;
}

.formula-editor__item {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  align-items: baseline;
}

.formula-editor__desc {
  color: var(--el-text-color-secondary);
  font-size: var(--el-font-size-small);
}

.formula-editor__field {
  margin: 0 var(--el-spacing-sm, 8px) var(--el-spacing-sm, 8px) 0;
}
</style>
