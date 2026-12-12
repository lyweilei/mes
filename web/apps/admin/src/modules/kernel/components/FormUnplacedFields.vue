<script setup lang="ts">
import { useI18n } from 'vue-i18n'

/** 表单设计里尚未放入任何分组的字段：可加入某个分组（不放置的字段渲染时追加到最后一个分组，ADR 0043 #2） */
defineProps<{
  keys: readonly string[]
  groups: readonly { index: number; label: string }[]
  labelOf: (key: string) => string
  disabled?: boolean
}>()
const emit = defineEmits<{ place: [key: string, group: number] }>()

const { t } = useI18n()
</script>

<template>
  <div class="form-unplaced">
    <div class="form-unplaced__hint">{{ t('ui.kernel.form_design.unplaced_hint') }}</div>
    <div v-for="key in keys" :key="key" class="form-unplaced__row">
      <span>{{ labelOf(key) }}</span>
      <el-dropdown
        v-if="!disabled && groups.length > 0"
        trigger="click"
        @command="(to: number) => emit('place', key, to)"
      >
        <el-button link type="primary">{{ t('ui.kernel.form_design.place_into') }}</el-button>
        <template #dropdown>
          <el-dropdown-menu>
            <el-dropdown-item v-for="group in groups" :key="group.index" :command="group.index">
              {{ group.label }}
            </el-dropdown-item>
          </el-dropdown-menu>
        </template>
      </el-dropdown>
    </div>
  </div>
</template>

<style scoped>
.form-unplaced__hint {
  margin-bottom: var(--el-spacing-xs, 4px);
  font-size: var(--el-font-size-extra-small);
  color: var(--el-text-color-secondary);
}

.form-unplaced__row {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  align-items: center;
}
</style>
