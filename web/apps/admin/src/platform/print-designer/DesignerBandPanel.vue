<script setup lang="ts">
// 页眉 / 页脚设置（点击画布上的页眉 / 页脚区进入，FE-321）：高度、背景、边框、内容三块、字号 / 粗细 / 颜色。
// 固定在纸张顶部 / 底部、不可拖动；一个模板各至多一个。
import type { PrintFieldsDto, PrintHeaderFooter } from '@mes/api-client'
import { useI18n } from 'vue-i18n'

import ContentInput from './ContentInput.vue'

const props = defineProps<{
  band: 'header' | 'footer'
  value: PrintHeaderFooter
  fields: PrintFieldsDto
  errors: ReadonlyMap<string, string>
}>()
const emit = defineEmits<{ change: [value: PrintHeaderFooter]; remove: [] }>()

const { t } = useI18n()

const set = (changes: Partial<PrintHeaderFooter>): void =>
  emit('change', { ...props.value, ...changes })
const error = (key: string): string | undefined => props.errors.get(`${props.band}.${key}`)
</script>

<template>
  <el-form label-position="top" size="small" class="bp" @submit.prevent>
    <div class="bp__title tw:font-bold tw:mb-ui-sm">
      {{ t(`ui.kernel.print_designer.${band}`) }}
    </div>
    <el-form-item :label="t('ui.kernel.print_designer.band_height')" :error="error('heightMm')">
      <el-input-number
        :model-value="value.heightMm ?? 15"
        :min="5"
        :max="100"
        :controls="false"
        data-test="band-height"
        @change="(v) => set({ heightMm: v ?? 15 })"
      />
    </el-form-item>
    <el-form-item :label="t('ui.kernel.print_designer.background')">
      <el-color-picker
        :model-value="value.background ?? null"
        @change="(v: string | null) => set({ background: v })"
      />
    </el-form-item>
    <div class="bp__row">
      <el-form-item
        :label="t('ui.kernel.print_designer.border_width')"
        :error="error('borderWidth')"
      >
        <el-input-number
          :model-value="value.borderWidth ?? 0.5"
          :min="0"
          :max="3"
          :step="0.1"
          :controls="false"
          @change="(v) => set({ borderWidth: v ?? 0.5 })"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_designer.border_color')">
        <el-color-picker
          :model-value="value.borderColor ?? '#E0E0E0'"
          @change="(v: string | null) => set({ borderColor: v ?? '#E0E0E0' })"
        />
      </el-form-item>
    </div>
    <el-form-item
      v-for="part in ['left', 'center', 'right'] as const"
      :key="part"
      :label="t(`ui.kernel.print_designer.band_${part}`)"
      :error="error(part)"
    >
      <ContentInput
        :model-value="value[part]"
        :fields="fields"
        allow-page
        :maxlength="200"
        :test-id="`band-${part}`"
        @update:model-value="(v) => set({ [part]: v ?? '' })"
      />
    </el-form-item>
    <div class="bp__row">
      <el-form-item :label="t('ui.kernel.print_designer.font_size')" :error="error('fontSize')">
        <el-input-number
          :model-value="value.fontSize ?? 10"
          :min="4"
          :max="72"
          :controls="false"
          @change="(v) => set({ fontSize: v ?? 10 })"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_designer.color')">
        <el-color-picker
          :model-value="value.color ?? '#000000'"
          @change="(v: string | null) => set({ color: v ?? '#000000' })"
        />
      </el-form-item>
    </div>
    <el-form-item>
      <el-checkbox :model-value="value.bold === true" @change="(v) => set({ bold: !!v })">
        {{ t('ui.kernel.print_designer.bold') }}
      </el-checkbox>
    </el-form-item>
    <el-button type="danger" plain size="small" data-test="band-remove" @click="emit('remove')">
      {{ t('ui.kernel.print_designer.band_remove') }}
    </el-button>
  </el-form>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.bp__row {
  @apply tw:grid tw:grid-cols-2 tw:gap-x-ui-sm;
}

.bp :deep(.el-input-number) {
  @apply tw:w-full;
}
</style>
