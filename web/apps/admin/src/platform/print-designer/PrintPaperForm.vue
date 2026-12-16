<script setup lang="ts">
// 纸张与页眉页脚设置（FE-301）：标准纸张或自定义宽高（标签纸）、方向、页边距、页眉页脚高度；
// 改动后所有元素按新尺寸重新收敛（`refitLayout`），缩放只影响画布显示。
import type { PrintLayout, PrintPaper } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { MAX_CUSTOM_MM, MIN_CUSTOM_MM, PAPER_SIZES, printArea, refitLayout } from './layout-model'

const model = defineModel<PrintLayout>({ required: true })
const scale = defineModel<number>('scale', { required: true })
defineProps<{ errors: ReadonlyMap<string, string> }>()

const { t } = useI18n()

const paper = computed(() => model.value.paper)
const isCustom = computed(() => paper.value.size === 'custom')

function setPaper(patch: Partial<PrintPaper>): void {
  const next: PrintPaper = { ...paper.value, ...patch }
  if (next.size === 'custom' && paper.value.size !== 'custom') {
    // 首次切到自定义：宽高取当前纸张实际尺寸（已含方向），并改为纵向，避免方向再交换一次
    const current = printArea(paper.value)
    next.widthMm ??= Math.min(current.pageWidth, MAX_CUSTOM_MM)
    next.heightMm ??= Math.min(current.pageHeight, MAX_CUSTOM_MM)
    next.orientation = 'portrait'
  }
  const area = printArea(next)
  // 尺寸暂时无效（如正在输入宽高）时只更新纸张，等有效后再收敛元素
  const valid = area.contentWidth >= 10 && area.bodyHeight >= 10
  const layout = { ...model.value, paper: next }
  model.value = valid ? refitLayout(layout) : layout
}
</script>

<template>
  <el-form label-width="72px" size="small" @submit.prevent>
    <el-form-item :label="t('ui.kernel.print_design.paper_size')">
      <el-select
        :model-value="paper.size"
        data-test="paper-size"
        @update:model-value="(value: string) => setPaper({ size: value })"
      >
        <el-option
          v-for="size in PAPER_SIZES"
          :key="size"
          :value="size"
          :label="size === 'custom' ? t('ui.kernel.print_design.paper_custom') : size"
        />
      </el-select>
    </el-form-item>
    <template v-if="isCustom">
      <el-form-item
        :label="t('ui.kernel.print_design.paper_width')"
        :error="errors.get('paper.widthMm')"
      >
        <el-input-number
          :model-value="paper.widthMm ?? undefined"
          :min="MIN_CUSTOM_MM"
          :max="MAX_CUSTOM_MM"
          controls-position="right"
          @update:model-value="(value: number | undefined) => setPaper({ widthMm: value ?? null })"
        />
      </el-form-item>
      <el-form-item
        :label="t('ui.kernel.print_design.paper_height')"
        :error="errors.get('paper.heightMm')"
      >
        <el-input-number
          :model-value="paper.heightMm ?? undefined"
          :min="MIN_CUSTOM_MM"
          :max="MAX_CUSTOM_MM"
          controls-position="right"
          @update:model-value="(value: number | undefined) => setPaper({ heightMm: value ?? null })"
        />
      </el-form-item>
    </template>
    <el-form-item :label="t('ui.kernel.print_design.orientation')">
      <el-radio-group
        :model-value="paper.orientation ?? 'portrait'"
        @update:model-value="
          (value: string | number | boolean | undefined) => setPaper({ orientation: String(value) })
        "
      >
        <el-radio-button value="portrait">
          {{ t('ui.kernel.print_design.portrait') }}
        </el-radio-button>
        <el-radio-button value="landscape">
          {{ t('ui.kernel.print_design.landscape') }}
        </el-radio-button>
      </el-radio-group>
    </el-form-item>
    <el-form-item :label="t('ui.kernel.print_design.margin')" :error="errors.get('paper.marginMm')">
      <el-input-number
        :model-value="paper.marginMm ?? 10"
        :min="0"
        :max="50"
        controls-position="right"
        data-test="margin"
        @update:model-value="(value: number | undefined) => setPaper({ marginMm: value ?? 0 })"
      />
    </el-form-item>
    <el-form-item
      :label="t('ui.kernel.print_design.header_height')"
      :error="errors.get('paper.headerHeightMm')"
    >
      <el-input-number
        :model-value="paper.headerHeightMm ?? 0"
        :min="0"
        :max="200"
        controls-position="right"
        data-test="header-height"
        @update:model-value="
          (value: number | undefined) => setPaper({ headerHeightMm: value ?? 0 })
        "
      />
    </el-form-item>
    <el-form-item
      :label="t('ui.kernel.print_design.footer_height')"
      :error="errors.get('paper.footerHeightMm')"
    >
      <el-input-number
        :model-value="paper.footerHeightMm ?? 0"
        :min="0"
        :max="200"
        controls-position="right"
        data-test="footer-height"
        @update:model-value="
          (value: number | undefined) => setPaper({ footerHeightMm: value ?? 0 })
        "
      />
    </el-form-item>
    <el-form-item :label="t('ui.kernel.print_design.zoom')">
      <el-slider v-model="scale" :min="1" :max="6" :step="0.5" />
    </el-form-item>
  </el-form>
</template>
