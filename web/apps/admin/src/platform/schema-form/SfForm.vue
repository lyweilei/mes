<script setup lang="ts">
import {
  checkFormSchema,
  cloneJson,
  getFieldValue,
  isSupportedSchemaVersion,
  setFieldValue,
  validateField,
  validateFormValues,
  type FieldError,
  type FormFieldSchema,
  type FormSchema,
  type JsonValue,
} from '@mes/shared'
import { computed, ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { fieldLabel, groupTitle, isKnownType } from './field-text'
import SfField from './SfField.vue'

/**
 * Schema 表单渲染器（契约 §4，07 规范 §4）。
 * 值通过 v-model 双向绑定（键路径见契约 §3.2）；校验与后端共用同一套规则（契约 §4.3）。
 * 父组件通过 ref 调用 validate() / setErrors()（服务端返回的 errors[]）/ clearErrors()。
 */
const props = defineProps<{
  schema: FormSchema
  /** reference / attachment 的显示文本（记录数据的 display） */
  display?: Record<string, string | string[]> | null
  /** 修改前的记录值，用于判定停用选项（编辑时传入记录的 values；新建时省略） */
  original?: Record<string, JsonValue> | null
}>()
const values = defineModel<Record<string, JsonValue>>({ required: true })

type Messages = Record<string, JsonValue>
const { t } = useI18n()

const supported = computed(() => isSupportedSchemaVersion(props.schema.schemaVersion))
const readonly = computed(() => props.schema.mode === 'view')
const fieldMap = computed(() => new Map(props.schema.fields.map((field) => [field.key, field])))

const groups = computed(() =>
  props.schema.groups.map((group) => {
    const columns = group.columns ?? props.schema.columns
    const fields = group.fields
      .map((key) => fieldMap.value.get(key))
      .filter((field): field is FormFieldSchema => field !== undefined && field.hidden !== true)
      .map((field) => ({ field, span: (24 / columns) * Math.min(field.span ?? 1, columns) }))
    return { code: group.code, title: groupTitle(t, group), fields }
  }),
)

/** 按字段键的错误；对应不到可见字段的错误作为表单级提示 */
const errors = ref(new Map<string, FieldError>())
const visibleKeys = computed(
  () => new Set(groups.value.flatMap((group) => group.fields.map((item) => item.field.key))),
)
const message = (error: FieldError) => t(error.messageKey, (error.args ?? {}) as Messages)

const formErrors = computed(() =>
  [...errors.value.values()]
    .filter((error) => !visibleKeys.value.has(error.field))
    .map((error) => {
      const field = fieldMap.value.get(error.field)
      return {
        key: error.field,
        text: `${field ? fieldLabel(t, field) : error.field}: ${message(error)}`,
      }
    }),
)

function fieldError(key: string): string {
  const error = errors.value.get(key)
  return error ? message(error) : ''
}

function setError(key: string, error: FieldError | null) {
  const next = new Map(errors.value)
  if (error) {
    next.set(key, error)
  } else {
    next.delete(key)
  }
  errors.value = next
}

const original = (key: string) => (props.original ? getFieldValue(props.original, key) : undefined)

/**
 * 最新的值：控件在同一时刻先发 update:modelValue 再发 change，父组件回传新值之前 v-model 仍是旧值，
 * 校验与连续修改都以这里为准
 */
const latest = shallowRef(values.value)
watch(values, (value) => (latest.value = value))

/** 输入时只清除该字段的错误（含服务端错误），离开或选定（change）时再校验，避免边输入边报错 */
function update(field: FormFieldSchema, value: JsonValue) {
  const next = cloneJson(latest.value)
  setFieldValue(next, field.key, value)
  latest.value = next
  values.value = next
  setError(field.key, null)
}

function validateOne(field: FormFieldSchema) {
  const value = getFieldValue(latest.value, field.key)
  setError(field.key, validateField(field, value, { original: original(field.key) }))
}

/** 校验全部字段并显示错误，返回是否通过 */
function validate(): boolean {
  const found = validateFormValues(props.schema, latest.value, props.original ?? undefined)
  errors.value = new Map(found.map((error) => [error.field, error]))
  return found.length === 0
}

/** 显示服务端返回的字段错误（ProblemDetails errors[]，契约 §8） */
function setErrors(list: readonly FieldError[]) {
  errors.value = new Map(list.map((error) => [error.field, error]))
}

function clearErrors() {
  errors.value = new Map()
}

defineExpose({ validate, setErrors, clearErrors })

watch(
  () => props.schema,
  (schema) => {
    clearErrors()
    if (import.meta.env.DEV) {
      const problems = checkFormSchema(schema)
      if (problems.length > 0) {
        console.warn(`[SfForm] ${schema.formCode} schema problems`, problems)
      }
    }
    for (const field of schema.fields.filter((item) => !isKnownType(item.type))) {
      console.warn(`[SfForm] unknown field type '${field.type}' of ${field.key}, shown as text`)
    }
  },
  { immediate: true },
)
</script>

<template>
  <el-result
    v-if="!supported"
    icon="warning"
    :title="t('ui.kernel.schema_form.version_unsupported')"
  />
  <el-form v-else class="sf-form" label-position="top" @submit.prevent>
    <el-alert
      v-if="formErrors.length > 0"
      type="error"
      :closable="false"
      class="sf-form__alert"
      :title="t('error.common.validation.failed')"
    >
      <div v-for="error in formErrors" :key="error.key">{{ error.text }}</div>
    </el-alert>
    <section v-for="group in groups" :key="group.code" class="sf-form__group">
      <h3 v-if="group.title" class="sf-form__group-title">{{ group.title }}</h3>
      <el-row :gutter="24">
        <el-col v-for="item in group.fields" :key="item.field.key" :span="item.span">
          <SfField
            :field="item.field"
            :model-value="getFieldValue(values, item.field.key)"
            :readonly="readonly"
            :object-code="schema.objectCode"
            :display="display"
            :error="fieldError(item.field.key)"
            @update:model-value="(value) => update(item.field, value)"
            @change="validateOne(item.field)"
          />
        </el-col>
      </el-row>
    </section>
  </el-form>
</template>

<style scoped>
.sf-form__alert {
  margin-bottom: var(--el-component-size);
}

.sf-form__group + .sf-form__group {
  margin-top: var(--el-component-size);
}

.sf-form__group-title {
  margin: 0 0 var(--el-component-size-small);
  padding-left: var(--el-border-width, 1px);
  font-size: var(--el-font-size-medium);
  font-weight: 600;
  color: var(--el-text-color-primary);
}
</style>
