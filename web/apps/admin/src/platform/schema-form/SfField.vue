<script setup lang="ts">
import type { FormFieldSchema, JsonValue } from '@mes/shared'
import { computed, inject, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { fieldHelp, fieldLabel, formatFieldValue, isEditableType } from './field-text'
import AttachmentUploader from '@/platform/attachments/AttachmentUploader.vue'

import { REFERENCE_LOOKUP } from '@/platform/schema-table/types'

import SfFieldControl from './SfFieldControl.vue'
import SfMultiReferenceSelect from './SfMultiReferenceSelect.vue'
import SfReferenceSelect from './SfReferenceSelect.vue'

/** 表单中的一个字段：标签、必填标记、控件或只读文本、帮助提示、错误 */
const props = defineProps<{
  field: FormFieldSchema
  modelValue: JsonValue | undefined
  /** 整张表单只读（mode = view） */
  readonly?: boolean
  /** 所属业务对象代码；附件字段上传时用 */
  objectCode?: string
  display?: Record<string, string | string[]> | null
  /** 已翻译的错误文案 */
  error?: string
}>()
const emit = defineEmits<{ 'update:modelValue': [value: JsonValue]; change: [] }>()

const { t, locale } = useI18n()

const label = computed(() => fieldLabel(t, props.field))
const help = computed(() => fieldHelp(t, props.field))
/** 必填标记：可编辑或有专用控件（附件）的必填字段；只读字段不标 */
const markRequired = computed(
  () => !props.readonly && !props.field.readonly && props.field.required === true,
)
const editable = computed(
  () => !props.readonly && !props.field.readonly && isEditableType(props.field.type),
)
/** 表头的引用字段：表单提供了候选查询（`lookup`）才可选择，否则仍显示为只读文本 */
const lookup = inject(REFERENCE_LOOKUP, undefined)
const editableReference = computed(
  () =>
    lookup !== undefined &&
    !props.readonly &&
    !props.field.readonly &&
    props.field.type === 'reference',
)
const editableMultiReference = computed(
  () =>
    lookup !== undefined &&
    !props.readonly &&
    !props.field.readonly &&
    props.field.type === 'multiReference',
)
const multiReferenceIds = computed(() =>
  Array.isArray(props.modelValue)
    ? props.modelValue.filter((item): item is string => typeof item === 'string')
    : [],
)
const multiReferenceLabels = computed(() => {
  const names = props.display?.[props.field.key]
  return Array.isArray(names) ? names : []
})
/** 刚选定的候选项标签：搜索结果里不再含它时，仍显示用户选的而不是记录原有的显示文本 */
const pickedLabel = ref<{ id: string; label: string } | null>(null)
const referenceLabel = computed(() => {
  if (pickedLabel.value && pickedLabel.value.id === props.modelValue) {
    return pickedLabel.value.label
  }
  const text = props.display?.[props.field.key]
  return typeof text === 'string' ? text : null
})
const referenceId = computed(() => (typeof props.modelValue === 'string' ? props.modelValue : null))
const isAttachment = computed(() => props.field.type === 'attachment' && props.objectCode)
const attachmentIds = computed({
  get: () =>
    Array.isArray(props.modelValue)
      ? props.modelValue.filter((item): item is string => typeof item === 'string')
      : [],
  set: (value: string[]) => emit('update:modelValue', value),
})
const attachmentNames = computed(() => {
  const names = props.display?.[props.field.key]
  return Array.isArray(names) ? names : null
})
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
    <AttachmentUploader
      v-if="isAttachment"
      v-model="attachmentIds"
      :object-code="objectCode!"
      :max-count="field.attachment?.maxCount"
      :accept="field.attachment?.accept"
      :max-size-mb="field.attachment?.maxSizeMb"
      :names="attachmentNames"
      :readonly="readonly || field.readonly === true"
      @change="emit('change')"
    />
    <SfReferenceSelect
      v-else-if="editableReference"
      :field="field"
      :model-value="referenceId"
      :label="referenceLabel"
      @update:model-value="(value) => emit('update:modelValue', value)"
      @pick="(item) => (pickedLabel = item)"
      @change="emit('change')"
    />
    <SfMultiReferenceSelect
      v-else-if="editableMultiReference"
      :field="field"
      :model-value="multiReferenceIds"
      :labels="multiReferenceLabels"
      @update:model-value="(value) => emit('update:modelValue', value)"
      @change="emit('change')"
    />
    <SfFieldControl
      v-else-if="editable"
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
