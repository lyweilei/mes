<script setup lang="ts">
// 模板配置（未选中组件时的右侧面板，FE-321）：纸张尺寸与方向、宽高、页边距、背景色、打印模式、页眉页脚开关。
import type { PrintLayoutV2 } from '@mes/api-client'
import { useI18n } from 'vue-i18n'

import {
  applyOrientation,
  keyPart,
  applyPaperSize,
  DEFAULT_MARGIN,
  PAPER_SIZES,
} from './layout-ops'

const props = defineProps<{ layout: PrintLayoutV2; errors: ReadonlyMap<string, string> }>()
const emit = defineEmits<{ change: [layout: PrintLayoutV2] }>()

const { t } = useI18n()

const paper = () => props.layout.paper
const margin = () => paper().margin ?? DEFAULT_MARGIN
const custom = () => paper().size === 'custom'

function setPaper(next: PrintLayoutV2['paper']): void {
  emit('change', { ...props.layout, paper: next })
}

function setSize(size: string): void {
  setPaper(applyPaperSize(paper(), size))
}

function setDimension(key: 'widthMm' | 'heightMm', value: number | undefined): void {
  if (value !== undefined) {
    setPaper({ ...paper(), [key]: value })
  }
}

function setMargin(key: 'top' | 'bottom' | 'left' | 'right', value: number | undefined): void {
  if (value !== undefined) {
    setPaper({ ...paper(), margin: { ...margin(), [key]: value } })
  }
}

function toggleBand(key: 'header' | 'footer', on: boolean): void {
  emit('change', { ...props.layout, [key]: on ? { heightMm: 15 } : null })
}

const error = (path: string): string | undefined => props.errors.get(path)
</script>

<template>
  <el-form label-position="top" class="tp" size="small" @submit.prevent>
    <el-form-item :label="t('ui.kernel.print_designer.paper_size')">
      <el-select :model-value="paper().size" data-test="paper-size" @change="setSize">
        <el-option
          v-for="size in PAPER_SIZES"
          :key="size"
          :value="size"
          :label="t(`ui.kernel.print_designer.size.${keyPart(size)}`)"
        />
      </el-select>
    </el-form-item>
    <el-form-item :label="t('ui.kernel.print_designer.orientation')">
      <el-radio-group
        :model-value="paper().orientation ?? 'portrait'"
        data-test="orientation"
        @change="(value) => setPaper(applyOrientation(paper(), String(value)))"
      >
        <el-radio-button value="portrait">{{
          t('ui.kernel.print_designer.portrait')
        }}</el-radio-button>
        <el-radio-button value="landscape">{{
          t('ui.kernel.print_designer.landscape')
        }}</el-radio-button>
      </el-radio-group>
    </el-form-item>
    <div class="tp__row">
      <el-form-item :label="t('ui.kernel.print_designer.width')" :error="error('paper.widthMm')">
        <el-input-number
          :model-value="paper().widthMm"
          :min="20"
          :max="1000"
          :disabled="!custom()"
          :controls="false"
          data-test="paper-width"
          @change="(value) => setDimension('widthMm', value ?? undefined)"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_designer.height')" :error="error('paper.heightMm')">
        <el-input-number
          :model-value="paper().heightMm"
          :min="20"
          :max="1000"
          :disabled="!custom()"
          :controls="false"
          data-test="paper-height"
          @change="(value) => setDimension('heightMm', value ?? undefined)"
        />
      </el-form-item>
    </div>
    <div class="tp__row">
      <el-form-item
        v-for="side in ['top', 'bottom', 'left', 'right'] as const"
        :key="side"
        :label="t(`ui.kernel.print_designer.margin.${side}`)"
        :error="error(`paper.margin.${side}`)"
      >
        <el-input-number
          :model-value="margin()[side]"
          :min="0"
          :max="50"
          :controls="false"
          :data-test="`margin-${side}`"
          @change="(value) => setMargin(side, value ?? undefined)"
        />
      </el-form-item>
    </div>
    <el-form-item :label="t('ui.kernel.print_designer.background')">
      <el-color-picker
        :model-value="paper().background ?? '#FFFFFF'"
        @change="(value: string | null) => setPaper({ ...paper(), background: value ?? '#FFFFFF' })"
      />
    </el-form-item>
    <el-form-item :label="t('ui.kernel.print_designer.mode')">
      <el-radio-group
        :model-value="layout.mode ?? 'default'"
        data-test="mode"
        @change="(value) => emit('change', { ...layout, mode: String(value) })"
      >
        <el-radio-button value="default">{{
          t('ui.kernel.print_designer.mode_default')
        }}</el-radio-button>
        <el-radio-button value="multiImage">{{
          t('ui.kernel.print_designer.mode_multi_image')
        }}</el-radio-button>
      </el-radio-group>
    </el-form-item>
    <el-form-item :label="t('ui.kernel.print_designer.header')">
      <el-switch
        :model-value="!!layout.header"
        data-test="header-on"
        @change="(on) => toggleBand('header', !!on)"
      />
    </el-form-item>
    <el-form-item :label="t('ui.kernel.print_designer.footer')">
      <el-switch
        :model-value="!!layout.footer"
        data-test="footer-on"
        @change="(on) => toggleBand('footer', !!on)"
      />
    </el-form-item>
    <div v-if="error('paper.margin')" class="tp__error tw:text-ui-xs tw:text-danger">
      {{ error('paper.margin') }}
    </div>
  </el-form>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.tp__row {
  @apply tw:grid tw:grid-cols-2 tw:gap-x-ui-sm;
}

.tp :deep(.el-input-number) {
  @apply tw:w-full;
}
</style>
