<script setup lang="ts">
// 列表工具栏的「打印」入口（FE-302）：按钮 + 打印对话框。配合 SfTable 的 selectable 使用，传入勾选的记录 ID。
// 是否显示由调用方用 v-permission 控制（对象声明的打印权限项）。
import { Printer } from '@element-plus/icons-vue'
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'

import PrintDialog from './PrintDialog.vue'

defineProps<{ objectCode: string; ids: string[]; compact?: boolean }>()
const emit = defineEmits<{ queued: [] }>()

const { t } = useI18n()
const open = ref(false)
</script>

<template>
  <!-- 单根节点：调用方的 v-permission 指令才能挂到组件上 -->
  <span class="print-button tw:inline-flex" :class="{ 'tw:ml-[12px]': !compact }">
    <el-button
      :icon="compact ? Printer : undefined"
      :disabled="ids.length === 0"
      @click="open = true"
    >
      {{
        !compact && ids.length > 0
          ? t('ui.kernel.print.entry_count', { count: ids.length })
          : t('ui.kernel.print.entry')
      }}
    </el-button>
    <PrintDialog
      v-if="open"
      v-model:open="open"
      :object-code="objectCode"
      :ids="ids"
      @queued="emit('queued')"
    />
  </span>
</template>
