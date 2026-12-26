<script setup lang="ts">
// 仅开发环境：演示公式编辑器（FE-202）。校验接口（后端暂无 HTTP 入口）用本地假实现代替：
// 只认识示例字段，且括号必须成对，用来观察行内错误提示。
import { ref, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'

import FormulaEditor from '@/platform/formula-editor/FormulaEditor.vue'

const { t } = useI18n()
const editor = useTemplateRef<InstanceType<typeof FormulaEditor>>('editor')
const expression = ref('IF([unit_hours] > 0, ROUND([setup_hours] + [unit_hours] * [qty], 2), 0)')
const fields = [
  { key: 'setup_hours', label: 'setup_hours' },
  { key: 'unit_hours', label: 'unit_hours' },
  { key: 'qty', label: 'qty' },
]

function problem(code: string, args: Record<string, unknown>) {
  return {
    status: 400,
    code: `kernel.formula.${code}`,
    messageKey: `error.kernel.formula.${code}`,
    args,
    traceId: 'dev',
  }
}

async function checker(text: string): Promise<void> {
  const unknown = [...text.matchAll(/\[([^\]]*)\]/g)].find(
    (match) => !fields.some((field) => field.key === match[1]),
  )
  if (unknown) {
    throw problem('unknown_field', { field: unknown[1] })
  }
  let depth = 0
  for (const [index, ch] of [...text].entries()) {
    depth += ch === '(' ? 1 : ch === ')' ? -1 : 0
    if (depth < 0) {
      throw problem('syntax_error', { line: 1, column: index + 1 })
    }
  }
  if (depth !== 0) {
    throw problem('syntax_error', { line: 1, column: text.length })
  }
}
</script>

<template>
  <el-card>
    <FormulaEditor ref="editor" v-model="expression" :fields="fields" :checker="checker" />
    <el-button class="formula-demo__validate" type="primary" @click="editor?.validate()">
      {{ t('common.action.save') }}
    </el-button>
  </el-card>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.formula-demo__validate {
  @apply tw:mt-ui-md;
}
</style>
