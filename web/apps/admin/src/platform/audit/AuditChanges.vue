<script setup lang="ts">
import type { FieldChange } from '@mes/api-client'
import { useI18n } from 'vue-i18n'

import { formatChangeValue } from './audit-format'

/** 一条日志的字段变化：字段名、旧值 → 新值（新增只有新值，删除只有旧值） */
defineProps<{ changes: readonly FieldChange[]; label: (key: string) => string }>()

const { t } = useI18n()
const ARROW = '→'
</script>

<template>
  <ul class="audit-changes">
    <li v-for="change in changes" :key="change.field" class="audit-changes__item">
      <span class="audit-changes__field">{{ label(change.field) }}</span>
      <span class="audit-changes__old">{{ formatChangeValue(t, change.old) }}</span>
      <span class="audit-changes__arrow">{{ ARROW }}</span>
      <span class="audit-changes__new">{{ formatChangeValue(t, change.new) }}</span>
    </li>
  </ul>
</template>

<style scoped>
.audit-changes {
  padding: 0;
  margin: 0;
  list-style: none;
}

.audit-changes__item {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  padding: 2px 0;
}

.audit-changes__field {
  min-width: 120px;
  color: var(--el-text-color-secondary);
}

.audit-changes__old {
  color: var(--el-text-color-placeholder);
  text-decoration: line-through;
}

.audit-changes__new {
  font-weight: 600;
}
</style>
