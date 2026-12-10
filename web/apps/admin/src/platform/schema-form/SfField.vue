<script setup lang="ts">
import type { FormFieldSchema, JsonValue } from '@mes/shared'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { fieldHelp, fieldLabel, formatFieldValue, isEditableType } from './field-text'
import SfFieldControl from './SfFieldControl.vue'

/** 表单中的一个字段：标签、必填标记、控件或只读文本、帮助提示、错误 */
const props = defineProps<{
  field: FormFieldSchema
  modelValue: JsonValue | undefined
  /** 整张表单只读（mode = view） */
  readonly?: boolean
  display?: Record<string, string | string[]> | null
  /** 已翻译的错误文案 */
  error?: string
}>()
const emit = defineEmits<{ 'update:modelValue': [value: JsonValue]; change: [] }>()

const { t, locale } = useI18n()

const label = computed(() => fieldLabel(t, props.field))
const help = computed(() => fieldHelp(t, props.field))
/** 必填标记：可编辑或待后续任务提供控件（引用、附件）的必填字段；只读字段不标 */
const markRequired = computed(
  () => !props.readonly && !props.field.readonly && props.field.required === true,
)
const editable = computed(
  () => !props.readonly && !props.field.readonly && isEditableType(props.field.type),
)
const shown = computed(() =>
  formatFieldValue(props.field, props.modelValue, {
    t,
    locale: locale.value,
    display: props.display,
  }),
)
</script>

<template>
  <el-form-item
    :label="label"
    :required="markRequired"
    :error="error"
    :data-field="field.key"
    class="sf-field"
  >
    <SfFieldControl
      v-if="editable"
      :field="field"
      :model-value="modelValue"
      @update:model-value="(value) => emit('update:modelValue', value)"
      @change="emit('change')"
    />
    <div v-else class="sf-field__text">
      <template v-if="Array.isArray(shown)">
        <el-tag v-for="item in shown" :key="item" type="info" class="sf-field__tag">
          {{ item }}
        </el-tag>
      </template>
      <template v-else>{{ shown }}</template>
    </div>
    <div v-if="help" class="sf-field__help">{{ help }}</div>
  </el-form-item>
</template>

<style scoped>
.sf-field :deep(.el-form-item__content) {
  flex-direction: column;
  align-items: stretch;
}

.sf-field__text {
  min-height: 32px;
  line-height: 32px;
  color: var(--el-text-color-regular);
  word-break: break-all;
  white-space: pre-wrap;
}

.sf-field__tag + .sf-field__tag {
  margin-left: var(--el-margin-xs, 4px);
}

.sf-field__help {
  font-size: var(--el-font-size-extra-small);
  line-height: 1.5;
  color: var(--el-text-color-secondary);
}
</style>
