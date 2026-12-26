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
    <li
      v-for="change in changes"
      :key="change.field"
      class="audit-changes__item tw:flex tw:gap-ui-sm tw:p-[2px_0]"
    >
      <span class="audit-changes__field tw:min-w-[120px] tw:text-muted">{{
        label(change.field)
      }}</span>
      <span class="audit-changes__old tw:text-placeholder tw:[text-decoration:line-through]">{{
        formatChangeValue(t, change.old)
      }}</span>
      <span class="audit-changes__arrow">{{ ARROW }}</span>
      <span class="audit-changes__new tw:font-semibold">{{
        formatChangeValue(t, change.new)
      }}</span>
    </li>
  </ul>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.audit-changes {
  @apply tw:p-0 tw:m-0 tw:[list-style:none];
}
</style>
