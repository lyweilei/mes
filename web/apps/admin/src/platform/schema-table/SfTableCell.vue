<script setup lang="ts">
import { getFieldValue, type ListFieldSchema, type RecordData } from '@mes/shared'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { formatFieldValue } from '@/platform/schema-form/field-text'

/** 列表单元格：与表单的只读展示同一套格式化（契约 §6.1，引用、附件取 display） */
const props = defineProps<{ field: ListFieldSchema; row: RecordData }>()

const { t, locale } = useI18n()

const shown = computed(() =>
  formatFieldValue(props.field, getFieldValue(props.row.values, props.field.key), {
    t,
    locale: locale.value,
    display: props.row.display,
  }),
)
</script>

<template>
  <span v-if="Array.isArray(shown)" class="sf-table-cell">
    <el-tag v-for="item in shown" :key="item" type="info" size="small" class="sf-table-cell__tag">
      {{ item }}
    </el-tag>
  </span>
  <span v-else class="sf-table-cell">{{ shown }}</span>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.sf-table-cell__tag + .sf-table-cell__tag {
  @apply tw:ml-[var(--el-margin-xs,_4px)];
}
</style>
