<script setup lang="ts">
// 线条与矩形的组件配置（FE-322）：边框粗细、线型、边框颜色；矩形另有填充色与圆角。
import type { PrintElementV2 } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

const props = defineProps<{
  element: PrintElementV2
  errors: ReadonlyMap<string, string>
  path: string
}>()
const emit = defineEmits<{ patch: [changes: Partial<PrintElementV2>] }>()

const { t } = useI18n()
const isRect = computed(() => props.element.type === 'rect')
const defaultWidth = computed(() => (isRect.value ? 0.5 : 0.4))
const error = (key: string): string | undefined => props.errors.get(`${props.path}.${key}`)
const styles = ['solid', 'dashed', 'dotted'] as const
</script>

<template>
  <div class="ps">
    <div class="ps__row">
      <el-form-item
        :label="t('ui.kernel.print_designer.border_width')"
        :error="error('borderWidth')"
      >
        <el-input-number
          :model-value="element.borderWidth ?? defaultWidth"
          :min="0.1"
          :max="10"
          :step="0.1"
          :precision="1"
          :controls="false"
          data-test="border-width"
          @change="(v) => emit('patch', { borderWidth: v ?? defaultWidth })"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_designer.border_color')">
        <el-color-picker
          :model-value="element.borderColor ?? '#000000'"
          @change="(v: string | null) => emit('patch', { borderColor: v ?? '#000000' })"
        />
      </el-form-item>
    </div>
    <el-form-item :label="t('ui.kernel.print_designer.line_style')">
      <el-radio-group
        :model-value="element.lineStyle ?? 'solid'"
        data-test="line-style"
        @change="(v) => emit('patch', { lineStyle: String(v) })"
      >
        <el-radio-button v-for="name in styles" :key="name" :value="name">
          {{ t(`ui.kernel.print_designer.line_${name}`) }}
        </el-radio-button>
      </el-radio-group>
    </el-form-item>
    <template v-if="isRect">
      <el-form-item :label="t('ui.kernel.print_designer.fill')">
        <el-color-picker
          :model-value="element.fill ?? null"
          clearable
          data-test="fill"
          @change="(v: string | null) => emit('patch', { fill: v })"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_designer.radius')" :error="error('radius')">
        <el-input-number
          :model-value="element.radius ?? 0"
          :min="0"
          :max="100"
          :step="0.5"
          :controls="false"
          data-test="radius"
          @change="(v) => emit('patch', { radius: v ?? 0 })"
        />
      </el-form-item>
    </template>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.ps__row {
  @apply tw:grid tw:grid-cols-2 tw:gap-x-ui-sm;
}

.ps :deep(.el-input-number) {
  @apply tw:w-full;
}
</style>
