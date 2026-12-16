<script setup lang="ts">
// 文本 / 条码内容输入（FE-301）：多行文本 + 「插入字段 / 页码」，插入 `{{字段键}}` 占位符。
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { appendPlaceholder, MAX_TEXT_LENGTH } from './layout-model'

const model = defineModel<string | null | undefined>({ required: true })
const props = withDefaults(
  defineProps<{
    rows: number
    /** 是否可插入页码占位符（只有页面文本由渲染器处理页码，条码内容不支持） */
    pageNumbers?: boolean
    /** 可插入的字段（键 + 显示名） */
    fields: readonly { key: string; label: string }[]
  }>(),
  { pageNumbers: true },
)

const { t } = useI18n()

const options = computed(() =>
  props.pageNumbers
    ? [
        ...props.fields,
        { key: 'page', label: t('ui.kernel.print_design.placeholder_page') },
        { key: 'pages', label: t('ui.kernel.print_design.placeholder_pages') },
      ]
    : props.fields,
)
</script>

<template>
  <div class="pd-content">
    <el-input v-model="model" type="textarea" :rows="rows" :maxlength="MAX_TEXT_LENGTH" />
    <el-select
      :model-value="undefined"
      filterable
      :placeholder="t('ui.kernel.print_design.insert_field')"
      @update:model-value="(key: string) => (model = appendPlaceholder(model, key))"
    >
      <el-option v-for="o in options" :key="o.key" :value="o.key" :label="o.label" />
    </el-select>
  </div>
</template>

<style scoped>
.pd-content {
  display: flex;
  flex-direction: column;
  gap: var(--el-spacing-xs, 4px);
  width: 100%;
}
</style>
