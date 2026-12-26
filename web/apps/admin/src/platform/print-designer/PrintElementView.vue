<script setup lang="ts">
// 画布上一个元素的内容示意（FE-301）：文字 / 字段显示成 `[字段名]`，与后端预览的示例数据一致。
import type { PrintElement } from '@mes/api-client'
import { useI18n } from 'vue-i18n'

const props = defineProps<{
  element: PrintElement
  /** 字段键 → 显示名 */
  fieldNames: ReadonlyMap<string, string>
}>()

const { t } = useI18n()

const fieldName = (key: string | null | undefined): string =>
  key ? (props.fieldNames.get(key) ?? key) : t('ui.kernel.print_design.field_unset')

/** 文本里的 `{{键}}` 换成 `[字段名]`，页码占位换成 1 */
function showText(text: string | null | undefined): string {
  return (text ?? '').replace(/\{\{\s*([^{}\s]+)\s*\}\}/g, (_, key: string) =>
    key === 'page' || key === 'pages' ? '1' : `[${fieldName(key)}]`,
  )
}

function lineText(): string {
  if (props.element.type === 'text') {
    return showText(props.element.text) || t('ui.kernel.print_design.type.text')
  }
  return `${props.element.label ?? ''}[${fieldName(props.element.fieldKey)}]`
}
</script>

<template>
  <div class="pd-view" :class="`pd-view--${element.type}`">
    <span v-if="element.type === 'text' || element.type === 'field'">{{ lineText() }}</span>
    <template v-else-if="element.type === 'barcode'">
      <span class="pd-view__hint tw:text-ui-xs tw:text-muted">
        {{ t(`ui.kernel.print_design.barcode.${element.barcodeFormat ?? 'qrcode'}`) }}
      </span>
      <span>{{ showText(element.text) }}</span>
    </template>
    <template v-else-if="element.type === 'image'">
      <img v-if="element.imageData" class="pd-view__image" :src="element.imageData" alt="" />
      <span v-else class="pd-view__hint tw:text-ui-xs tw:text-muted">{{
        t('ui.kernel.print_design.type.image')
      }}</span>
    </template>
    <div
      v-else-if="element.type === 'table'"
      class="pd-view__row tw:flex tw:[background:var(--el-fill-color-light)]"
    >
      <span
        v-for="(column, index) in element.columns ?? []"
        :key="index"
        class="pd-view__cell tw:flex-1 tw:min-w-0 tw:p-[0_2px] tw:overflow-hidden tw:text-ellipsis tw:whitespace-nowrap tw:[border-right:1px_solid_var(--el-border-color)]"
      >
        {{ column.title }}
      </span>
      <span
        v-if="(element.columns ?? []).length === 0"
        class="pd-view__hint tw:text-ui-xs tw:text-muted"
      >
        {{ t('ui.kernel.print_design.table_no_columns') }}
      </span>
    </div>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.pd-view {
  @apply tw:w-full tw:h-full tw:overflow-hidden tw:pointer-events-none;
}

.pd-view--barcode {
  @apply tw:flex tw:flex-col tw:items-center tw:justify-center tw:[background:repeating-linear-gradient(_90deg,_var(--el-fill-color-darker)_0_2px,_var(--el-fill-color-light)_2px_4px_)];
}

.pd-view__image {
  @apply tw:w-full tw:h-full tw:object-contain;
}
</style>
