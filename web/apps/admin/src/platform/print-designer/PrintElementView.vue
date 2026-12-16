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
      <span class="pd-view__hint">
        {{ t(`ui.kernel.print_design.barcode.${element.barcodeFormat ?? 'qrcode'}`) }}
      </span>
      <span>{{ showText(element.text) }}</span>
    </template>
    <template v-else-if="element.type === 'image'">
      <img v-if="element.imageData" class="pd-view__image" :src="element.imageData" alt="" />
      <span v-else class="pd-view__hint">{{ t('ui.kernel.print_design.type.image') }}</span>
    </template>
    <div v-else-if="element.type === 'table'" class="pd-view__row">
      <span v-for="(column, index) in element.columns ?? []" :key="index" class="pd-view__cell">
        {{ column.title }}
      </span>
      <span v-if="(element.columns ?? []).length === 0" class="pd-view__hint">
        {{ t('ui.kernel.print_design.table_no_columns') }}
      </span>
    </div>
  </div>
</template>

<style scoped>
.pd-view {
  width: 100%;
  height: 100%;
  overflow: hidden;
  pointer-events: none;
}

.pd-view--barcode {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  background: repeating-linear-gradient(
    90deg,
    var(--el-fill-color-darker) 0 2px,
    var(--el-fill-color-light) 2px 4px
  );
}

.pd-view__hint {
  font-size: var(--el-font-size-extra-small);
  color: var(--el-text-color-secondary);
}

.pd-view__image {
  width: 100%;
  height: 100%;
  object-fit: contain;
}

.pd-view__row {
  display: flex;
  background: var(--el-fill-color-light);
}

.pd-view__cell {
  flex: 1;
  min-width: 0;
  padding: 0 2px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  border-right: 1px solid var(--el-border-color);
}
</style>
