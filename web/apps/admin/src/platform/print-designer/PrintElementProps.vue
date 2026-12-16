<script setup lang="ts">
// 元素属性面板（FE-301）：位置尺寸与各类型专属属性；错误按后端同路径（`elements[i].…`）显示在对应控件上。
import type { PrintElement, PrintFieldsDto } from '@mes/api-client'
import { ElMessage } from 'element-plus'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import {
  BARCODE_FORMATS,
  imageBytes,
  LINE_SHAPES,
  MAX_IMAGE_BYTES,
  MAX_LABEL_LENGTH,
  type Band,
} from './layout-model'
import PrintContentInput from './PrintContentInput.vue'
import PrintTextStyle from './PrintTextStyle.vue'
import PrintTableColumns from './PrintTableColumns.vue'
import { printFieldName } from './print-fields'

const props = defineProps<{
  element: PrintElement
  fields: PrintFieldsDto
  /** 可用的区域（没有页眉 / 页脚高度的区域不可选） */
  bands: readonly Band[]
  /** 该元素错误的路径前缀，如 `elements[2]` */
  path: string
  errors: ReadonlyMap<string, string>
}>()

const emit = defineEmits<{
  update: [element: PrintElement]
  remove: []
}>()

const { t } = useI18n()

const headerFields = computed(() =>
  props.fields.fields.map((field) => ({ key: field.key, label: printFieldName(t, field) })),
)
const detailKeys = computed(() => props.fields.details.map((detail) => detail.key))
const detailFields = computed(() => {
  const detail = props.fields.details.find((item) => item.key === props.element.detailKey)
  return (detail?.fields ?? []).map((field) => ({
    key: field.key,
    label: printFieldName(t, field),
  }))
})
const columns = computed(() => props.element.columns ?? [])
const isTable = computed(() => props.element.type === 'table')
const hasText = computed(() => ['text', 'field'].includes(props.element.type))

const err = (name: string): string | undefined => props.errors.get(`${props.path}.${name}`)

function set(patch: Partial<PrintElement>): void {
  emit('update', { ...props.element, ...patch })
}

const num = (value: number | null | undefined): number | null => value ?? null

function onFieldChange(key: string): void {
  const label = headerFields.value.find((field) => field.key === key)?.label ?? ''
  set({ fieldKey: key, label: props.element.label ? props.element.label : `${label}：` })
}

function onDetailChange(key: string): void {
  set({ detailKey: key, columns: [] })
}

function onImageSelected(event: Event): void {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) {
    return
  }
  if (!['image/png', 'image/jpeg'].includes(file.type)) {
    ElMessage.error(t('ui.kernel.print_design.image_type'))
    return
  }
  if (file.size > MAX_IMAGE_BYTES) {
    ElMessage.error(t('ui.kernel.print_design.image_too_large', { max: MAX_IMAGE_BYTES / 1024 }))
    return
  }
  const reader = new FileReader()
  reader.onload = () => {
    if (typeof reader.result === 'string' && imageBytes(reader.result) !== null) {
      set({ imageData: reader.result })
    }
  }
  reader.readAsDataURL(file)
}
</script>

<template>
  <el-form label-width="84px" size="small" class="pd-props" @submit.prevent>
    <el-form-item :label="t('ui.kernel.print_design.prop.type')">
      <span>{{ t(`ui.kernel.print_design.type.${element.type}`) }}</span>
      <el-button class="pd-props__remove" type="danger" link @click="emit('remove')">
        {{ t('common.action.delete') }}
      </el-button>
    </el-form-item>

    <el-form-item :label="t('ui.kernel.print_design.prop.band')" :error="err('band')">
      <el-select
        :model-value="element.band"
        :disabled="isTable"
        @update:model-value="(value: string) => set({ band: value })"
      >
        <el-option
          v-for="band in bands"
          :key="band"
          :value="band"
          :label="t(`ui.kernel.print_design.band.${band}`)"
        />
      </el-select>
    </el-form-item>

    <div class="pd-props__grid">
      <el-form-item :label="t('ui.kernel.print_design.prop.x')" :error="err('x')">
        <el-input-number
          :model-value="element.x"
          :step="0.5"
          :precision="2"
          :min="0"
          controls-position="right"
          @update:model-value="(value: number | undefined) => set({ x: value ?? 0 })"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_design.prop.y')" :error="err('y')">
        <el-input-number
          :model-value="element.y"
          :step="0.5"
          :precision="2"
          :min="0"
          controls-position="right"
          @update:model-value="(value: number | undefined) => set({ y: value ?? 0 })"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_design.prop.width')" :error="err('width')">
        <el-input-number
          :model-value="element.width"
          :step="0.5"
          :precision="2"
          :min="1"
          controls-position="right"
          @update:model-value="(value: number | undefined) => set({ width: value ?? 1 })"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_design.prop.height')" :error="err('height')">
        <el-input-number
          :model-value="num(element.height)"
          :step="0.5"
          :precision="2"
          :min="0.1"
          controls-position="right"
          @update:model-value="(value: number | undefined) => set({ height: value ?? null })"
        />
      </el-form-item>
    </div>

    <template v-if="element.type === 'text'">
      <el-form-item :label="t('ui.kernel.print_design.prop.text')" :error="err('text')">
        <PrintContentInput
          :model-value="element.text"
          :rows="3"
          :fields="headerFields"
          @update:model-value="(value) => set({ text: value })"
        />
      </el-form-item>
    </template>

    <template v-if="element.type === 'field'">
      <el-form-item :label="t('ui.kernel.print_design.prop.field')" :error="err('fieldKey')">
        <el-select
          :model-value="element.fieldKey ?? ''"
          filterable
          @update:model-value="onFieldChange"
        >
          <el-option
            v-for="field in headerFields"
            :key="field.key"
            :value="field.key"
            :label="field.label"
          />
        </el-select>
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_design.prop.label')" :error="err('label')">
        <el-input
          :maxlength="MAX_LABEL_LENGTH"
          :model-value="element.label ?? ''"
          @update:model-value="(value: string) => set({ label: value })"
        />
      </el-form-item>
    </template>

    <template v-if="element.type === 'barcode'">
      <el-form-item
        :label="t('ui.kernel.print_design.prop.barcode_format')"
        :error="err('barcodeFormat')"
      >
        <el-select
          :model-value="element.barcodeFormat ?? 'qrcode'"
          @update:model-value="(value: string) => set({ barcodeFormat: value })"
        >
          <el-option
            v-for="format in BARCODE_FORMATS"
            :key="format"
            :value="format"
            :label="t(`ui.kernel.print_design.barcode.${format}`)"
          />
        </el-select>
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_design.prop.barcode_text')" :error="err('text')">
        <PrintContentInput
          :model-value="element.text"
          :rows="2"
          :fields="headerFields"
          @update:model-value="(value) => set({ text: value })"
        />
        <div v-if="element.barcodeFormat === 'code128'" class="pd-props__hint">
          {{ t('ui.kernel.print_design.code128_hint') }}
        </div>
      </el-form-item>
      <el-form-item
        v-if="element.barcodeFormat === 'code128'"
        :label="t('ui.kernel.print_design.prop.show_text')"
      >
        <el-switch
          :model-value="element.showText ?? false"
          @update:model-value="
            (value: string | number | boolean | undefined) => set({ showText: value === true })
          "
        />
      </el-form-item>
    </template>

    <template v-if="element.type === 'image'">
      <el-form-item :label="t('ui.kernel.print_design.prop.image')" :error="err('imageData')">
        <input
          type="file"
          accept="image/png,image/jpeg"
          data-test="image-input"
          @change="onImageSelected"
        />
        <div class="pd-props__hint">
          {{ t('ui.kernel.print_design.image_hint', { max: MAX_IMAGE_BYTES / 1024 }) }}
        </div>
      </el-form-item>
    </template>

    <template v-if="element.type === 'line'">
      <el-form-item :label="t('ui.kernel.print_design.prop.shape')" :error="err('shape')">
        <el-select
          :model-value="element.shape ?? 'horizontal'"
          @update:model-value="(value: string) => set({ shape: value })"
        >
          <el-option
            v-for="shape in LINE_SHAPES"
            :key="shape"
            :value="shape"
            :label="t(`ui.kernel.print_design.shape.${shape}`)"
          />
        </el-select>
      </el-form-item>
    </template>

    <template v-if="isTable">
      <el-form-item :label="t('ui.kernel.print_design.prop.detail')" :error="err('detailKey')">
        <el-select
          :model-value="element.detailKey ?? ''"
          :placeholder="t('common.placeholder.select')"
          @update:model-value="onDetailChange"
        >
          <el-option v-for="key in detailKeys" :key="key" :value="key" :label="key" />
        </el-select>
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_design.prop.row_height')" :error="err('rowHeight')">
        <el-input-number
          :model-value="num(element.rowHeight)"
          :step="0.5"
          :precision="1"
          :min="3"
          :max="50"
          controls-position="right"
          @update:model-value="(value: number | undefined) => set({ rowHeight: value ?? null })"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_design.prop.columns')" :error="err('columns')">
        <PrintTableColumns
          :model-value="columns"
          :fields="detailFields"
          :path="`${path}.columns`"
          :errors="errors"
          @update:model-value="(value) => set({ columns: value })"
        />
      </el-form-item>
    </template>

    <PrintTextStyle
      v-if="hasText || isTable || element.type === 'barcode'"
      :element="element"
      :path="path"
      :errors="errors"
      @update="(value) => emit('update', value)"
    />
  </el-form>
</template>

<style scoped>
.pd-props__remove {
  margin-left: auto;
}

.pd-props__grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  column-gap: var(--el-spacing-sm, 8px);
}

.pd-props__hint {
  width: 100%;
  font-size: var(--el-font-size-extra-small);
  line-height: 1.5;
  color: var(--el-text-color-secondary);
}
</style>
