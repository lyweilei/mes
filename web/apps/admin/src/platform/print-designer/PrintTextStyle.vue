<script setup lang="ts">
// 字号 / 加粗 / 对齐（FE-301）：文本、字段、表格、条码共用；加粗与对齐只对文本和字段开放。
import type { PrintElement } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { ALIGNS } from './layout-model'

const props = defineProps<{
  element: PrintElement
  path: string
  errors: ReadonlyMap<string, string>
}>()
const emit = defineEmits<{ update: [element: PrintElement] }>()

const { t } = useI18n()

const textual = computed(() => ['text', 'field'].includes(props.element.type))
const err = (name: string): string | undefined => props.errors.get(`${props.path}.${name}`)
const set = (patch: Partial<PrintElement>): void => emit('update', { ...props.element, ...patch })
</script>

<template>
  <div>
    <div class="pd-style__grid">
      <el-form-item :label="t('ui.kernel.print_design.prop.font_size')" :error="err('fontSize')">
        <el-input-number
          :model-value="element.fontSize ?? 10"
          :min="4"
          :max="72"
          controls-position="right"
          @update:model-value="(value: number | undefined) => set({ fontSize: value ?? null })"
        />
      </el-form-item>
      <el-form-item v-if="textual" :label="t('ui.kernel.print_design.prop.bold')">
        <el-switch
          :model-value="element.bold ?? false"
          @update:model-value="
            (value: string | number | boolean | undefined) => set({ bold: value === true })
          "
        />
      </el-form-item>
    </div>
    <el-form-item
      v-if="textual"
      :label="t('ui.kernel.print_design.prop.align')"
      :error="err('align')"
    >
      <el-radio-group
        :model-value="element.align ?? 'left'"
        @update:model-value="
          (value: string | number | boolean | undefined) => set({ align: String(value) })
        "
      >
        <el-radio-button v-for="align in ALIGNS" :key="align" :value="align">
          {{ t(`ui.kernel.print_design.align.${align}`) }}
        </el-radio-button>
      </el-radio-group>
    </el-form-item>
  </div>
</template>

<style scoped>
.pd-style__grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  column-gap: var(--el-spacing-sm, 8px);
}
</style>
