<script setup lang="ts">
// 行操作收纳：collapsed 时把默认插槽里的操作收进「操作」弹出菜单（纵向排列），否则原样平铺。
import { ArrowDown } from '@element-plus/icons-vue'
import { useI18n } from 'vue-i18n'

defineProps<{ collapsed?: boolean }>()
const { t } = useI18n()
</script>

<template>
  <slot v-if="!collapsed" />
  <el-popover v-else trigger="click" placement="bottom-end" :width="160" :offset="4">
    <template #reference>
      <el-button link type="primary" class="sf-row-actions__trigger">
        {{ t('common.label.actions') }}
        <el-icon class="tw:ml-0.5"><ArrowDown /></el-icon>
      </el-button>
    </template>
    <div class="sf-row-actions__menu"><slot /></div>
  </el-popover>
</template>

<style scoped>
.sf-row-actions__menu {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 4px;
}
.sf-row-actions__menu :deep(.el-button) {
  margin: 0;
}
</style>
