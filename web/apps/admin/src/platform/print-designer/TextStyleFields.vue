<script setup lang="ts">
// 文字样式（FE-322）：字号、加粗 / 斜体 / 下划线、对齐、颜色。文本、单元格、列的表头与明细行样式共用。
import { useI18n } from 'vue-i18n'

export interface TextStyleValue {
  fontSize?: number | null
  bold?: boolean | null
  italic?: boolean | null
  underline?: boolean | null
  align?: string | null
  color?: string | null
}

const props = withDefaults(
  defineProps<{
    value: TextStyleValue
    defaultFontSize: number
    /** 列的表头 / 明细行样式没有斜体与下划线 */
    simple?: boolean
    error?: string
  }>(),
  { error: undefined },
)
const emit = defineEmits<{ change: [changes: TextStyleValue] }>()

const { t } = useI18n()
const toggles = ['bold', 'italic', 'underline'] as const
const aligns = ['left', 'center', 'right'] as const

const shown = () => (props.simple ? toggles.slice(0, 1) : toggles)
</script>

<template>
  <div class="ts">
    <div class="ts__row">
      <el-form-item :label="t('ui.kernel.print_designer.font_size')" :error="error">
        <el-input-number
          :model-value="value.fontSize ?? defaultFontSize"
          :min="4"
          :max="72"
          :controls="false"
          data-test="font-size"
          @change="(v) => emit('change', { fontSize: v ?? defaultFontSize })"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_designer.color')">
        <el-color-picker
          :model-value="value.color ?? '#000000'"
          @change="(v: string | null) => emit('change', { color: v ?? '#000000' })"
        />
      </el-form-item>
    </div>
    <el-form-item :label="t('ui.kernel.print_designer.text_style')">
      <el-checkbox
        v-for="name in shown()"
        :key="name"
        :model-value="value[name] === true"
        :data-test="name"
        @change="(v) => emit('change', { [name]: !!v })"
      >
        {{ t(`ui.kernel.print_designer.${name}`) }}
      </el-checkbox>
    </el-form-item>
    <el-form-item :label="t('ui.kernel.print_designer.align')">
      <el-radio-group
        :model-value="value.align ?? 'left'"
        data-test="align"
        @change="(v) => emit('change', { align: String(v) })"
      >
        <el-radio-button v-for="name in aligns" :key="name" :value="name">
          {{ t(`ui.kernel.print_designer.align_${name}`) }}
        </el-radio-button>
      </el-radio-group>
    </el-form-item>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.ts__row {
  @apply tw:grid tw:grid-cols-2 tw:gap-x-ui-sm;
}

.ts :deep(.el-input-number) {
  @apply tw:w-full;
}
</style>
