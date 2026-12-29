<script setup lang="ts">
import {
  checkFormSchema,
  cloneJson,
  getFieldValue,
  isSupportedSchemaVersion,
  setFieldValue,
  validateDetails,
  validateField,
  validateFormValues,
  type FieldError,
  type FormFieldSchema,
  type FormSchema,
  type JsonValue,
  type RecordData,
} from '@mes/shared'
import { computed, inject, provide, ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { fieldLabel, groupTitle, isKnownType } from './field-text'
import { REFERENCE_LOOKUP, type ReferenceLookup } from '@/platform/schema-table/types'

import SfDetailPicker from './SfDetailPicker.vue'
import SfDetailTable from './SfDetailTable.vue'
import SfField from './SfField.vue'

/**
 * Schema 表单渲染器（契约 §4，07 规范 §4）。
 * 值通过 v-model 双向绑定（键路径见契约 §3.2）；校验与后端共用同一套规则（契约 §4.3）。
 * 父组件通过 ref 调用 validate() / setErrors()（服务端返回的 errors[]）/ clearErrors()。
 */
const props = defineProps<{
  schema: FormSchema
  singleColumn?: boolean
  /** reference / attachment 的显示文本（记录数据的 display） */
  display?: Record<string, string | string[]> | null
  /** 修改前的记录值，用于判定停用选项（编辑时传入记录的 values；新建时省略） */
  original?: Record<string, JsonValue> | null
  /** 明细引用列的显示文本（记录数据的 detailDisplay） */
  detailDisplay?: RecordData['detailDisplay']
  /** 表头引用字段的候选项属性（记录数据的 attrs），数量列 unitFrom 指向表头字段时使用 */
  attrs?: RecordData['attrs']
  /** 明细引用列的候选项属性（记录数据的 detailAttrs） */
  detailAttrs?: RecordData['detailAttrs']
  /** 明细引用列的候选查询 */
  lookup?: ReferenceLookup
}>()
const values = defineModel<Record<string, JsonValue>>({ required: true })

type Messages = Record<string, JsonValue>
const { t } = useI18n()

// 页面传入的优先；缺省用应用级的 lookup（main.ts 提供，ADR 0064）
provide(REFERENCE_LOOKUP, props.lookup ?? inject(REFERENCE_LOOKUP, undefined))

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

/** 子表自己显示的错误：子表级、整行与可见列的单元格错误 */
function shownInDetail(path: string): boolean {
  return (props.schema.details ?? []).some((detail) => {
    if (path === detail.key) {
      return true
    }
    const match = new RegExp(`^${detail.key}\\[\\d+\\](?:\\.(.+))?$`).exec(path)
    return (
      match !== null &&
      (match[1] === undefined ||
        detail.fields.some((column) => column.key === match[1] && column.hidden !== true))
    )
  })
}

const detailErrors = computed(
  () => new Map([...errors.value].map(([path, error]) => [path, message(error)] as const)),
)

const formErrors = computed(() =>
  [...errors.value.values()]
    .filter((error) => !visibleKeys.value.has(error.field) && !shownInDetail(error.field))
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

const detailRowsOf = (key: string, source: Record<string, JsonValue> = latest.value) => {
  const rows = source[key]
  return (Array.isArray(rows) ? rows : []) as Record<string, JsonValue>[]
}

/** 子表整体替换（增删、调序、编辑单元格）；子表级错误（行数）随之失效 */
function updateRows(key: string, rows: Record<string, JsonValue>[]) {
  const next = cloneJson(latest.value)
  next[key] = rows
  latest.value = next
  values.value = next
  const kept = new Map(errors.value)
  kept.delete(key)
  errors.value = kept
}

/** 增删、调序后行下标变了，该子表按下标记的错误全部失效（新行 id 都是 null，无法靠 id 判断） */
function clearRowErrors(key: string) {
  errors.value = new Map([...errors.value].filter(([path]) => !path.startsWith(`${key}[`)))
}

/** 单元格编辑完成时校验该格，行数限制也随之重新判断 */
function validateCell(detailKey: string, index: number, column: FormFieldSchema) {
  const path = `${detailKey}[${index}].${column.key}`
  const row = detailRowsOf(detailKey)[index]
  const next = new Map(errors.value)
  next.delete(path)
  const before = props.original
    ? detailRowsOf(detailKey, props.original).find((item) => item.id === row?.id && row?.id != null)
    : undefined
  const error = row
    ? validateField(column, getFieldValue(row, column.key), {
        original: before ? getFieldValue(before, column.key) : undefined,
      })
    : null
  if (error) {
    next.set(path, { ...error, field: path })
  }
  errors.value = next
}

/** fill 带出到表头字段（契约 §3.5） */
function fillHeader(path: string, value: JsonValue) {
  const field = fieldMap.value.get(path)
  if (field) {
    update(field, value)
  }
}

/** 校验全部字段并显示错误，返回是否通过 */
function validate(): boolean {
  const found = [
    ...validateFormValues(props.schema, latest.value, props.original ?? undefined),
    ...validateDetails(props.schema, latest.value, props.original ?? undefined),
  ]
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
  <el-form
    v-else
    class="sf-form"
    :label-position="singleColumn ? 'left' : 'top'"
    :label-width="singleColumn ? 'var(--sf-label-width, 124px)' : undefined"
    @submit.prevent
  >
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
      <h3
        v-if="group.title && (!singleColumn || groups.length > 1)"
        class="sf-form__group-title tw:m-[0_0_var(--el-component-size-small)] tw:pl-[var(--el-border-width,_1px)] tw:text-ui-md tw:font-semibold tw:text-heading"
      >
        {{ group.title }}
      </h3>
      <el-row :gutter="24">
        <el-col
          v-for="item in group.fields"
          :key="item.field.key"
          :span="singleColumn ? 24 : item.span"
        >
          <SfField
            :field="item.field"
            :model-value="getFieldValue(values, item.field.key)"
            :readonly="readonly"
            :object-code="schema.objectCode"
            :display="display"
            :error="fieldError(item.field.key)"
            @update:model-value="(value) => update(item.field, value)"
            @change="validateOne(item.field)"
          >
            <template v-if="$slots.fieldIcon" #icon
              ><slot name="fieldIcon" :field="item.field"
            /></template>
          </SfField>
        </el-col>
      </el-row>
    </section>
    <template v-for="detail in schema.details ?? []" :key="detail.key">
      <SfDetailPicker
        v-if="detail.layout === 'picker'"
        class="sf-form__group"
        :detail="detail"
        :model-value="detailRowsOf(detail.key)"
        :readonly="readonly"
        :display="detailDisplay?.[detail.key]"
        :attrs="detailAttrs?.[detail.key]"
        :errors="detailErrors"
        @update:model-value="(rows) => updateRows(detail.key, rows)"
      />
      <SfDetailTable
        v-else
        class="sf-form__group"
        :detail="detail"
        :model-value="detailRowsOf(detail.key)"
        :readonly="readonly"
        :header-values="values"
        :display="detailDisplay?.[detail.key]"
        :attrs="detailAttrs?.[detail.key]"
        :header-attrs="attrs"
        :errors="detailErrors"
        @update:model-value="(rows) => updateRows(detail.key, rows)"
        @cell-change="(index, column) => validateCell(detail.key, index, column)"
        @reshape="clearRowErrors(detail.key)"
        @fill-header="fillHeader"
      />
    </template>
  </el-form>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.sf-form__alert {
  @apply tw:mb-[var(--el-component-size)];
}

.sf-form__group + .sf-form__group {
  @apply tw:mt-[var(--el-component-size)];
}
</style>
