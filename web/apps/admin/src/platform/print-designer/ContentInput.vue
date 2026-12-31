<script setup lang="ts">
// 内容输入（FE-322）：手输文字，或点「＋」选字段插入 `{{字段键}}`，可混写。
// 文本、二维码、静态表格单元格、动态列表的列、页眉页脚共用；用 `scope` 与 `accept` 限制可选字段。
import type { PrintFieldDto, PrintFieldsDto } from '@mes/api-client'
import type { InputInstance } from 'element-plus'
import { computed, nextTick, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import FieldPickerDialog from './FieldPickerDialog.vue'
import { buildFieldTree, insertPlaceholder } from './field-tree'

const props = withDefaults(
  defineProps<{
    fields: PrintFieldsDto
    /** `main`（主表 + 系统变量）或明细表键 */
    scope?: string
    accept?: (field: PrintFieldDto) => boolean
    allowPage?: boolean
    withoutSystem?: boolean
    multiline?: boolean
    maxlength?: number
    error?: string
    testId?: string
  }>(),
  {
    scope: 'main',
    maxlength: 500,
    testId: 'content',
    accept: undefined,
    error: undefined,
  },
)
const content = defineModel<string | null | undefined>({ required: true })

const { t } = useI18n()
const open = ref(false)
const input = ref<InputInstance | null>(null)

const nodes = computed(() =>
  buildFieldTree(t, props.fields, {
    scope: props.scope,
    accept: props.accept,
    allowPage: props.allowPage,
    withoutSystem: props.withoutSystem,
  }),
)

/** 光标位置：点「＋」时输入框会失焦，但选区仍保留在元素上 */
function caret(): { start: number; end: number } | null {
  const element = input.value?.textarea ?? input.value?.input
  return element && element.selectionStart !== null
    ? { start: element.selectionStart, end: element.selectionEnd ?? element.selectionStart }
    : null
}

let remembered: { start: number; end: number } | null = null
function show(): void {
  remembered = caret()
  open.value = true
}

async function insert(key: string): Promise<void> {
  const result = insertPlaceholder(content.value ?? '', key, remembered)
  content.value = result.content.slice(0, props.maxlength)
  await nextTick()
  const element = input.value?.textarea ?? input.value?.input
  element?.focus()
  element?.setSelectionRange(result.caret, result.caret)
}
</script>

<template>
  <div class="ci">
    <el-input
      ref="input"
      v-model="content as string"
      :type="multiline ? 'textarea' : 'text'"
      :rows="3"
      :maxlength="maxlength"
      :class="{ 'is-error': error }"
      :data-test="testId"
    />
    <el-button
      size="small"
      class="ci__add"
      :disabled="nodes.length === 0"
      data-test="insert-field"
      @click="show"
    >
      {{ t('ui.kernel.print_designer.insert_field') }}
    </el-button>
    <div v-if="error" class="tw:text-ui-xs tw:text-danger">{{ error }}</div>
    <FieldPickerDialog v-model="open" :nodes="nodes" @pick="insert" />
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.ci {
  @apply tw:w-full;
}

.ci__add {
  @apply tw:mt-ui-xs;
}
</style>
