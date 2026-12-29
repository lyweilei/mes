<script setup lang="ts">
// 列表工具栏的「导入」入口（FE-303）：按钮 + 导入向导。是否显示由调用方用 v-permission 控制。
import { Upload } from '@element-plus/icons-vue'
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'

import type { ImportResultDto } from './import-result'
import ImportWizard from './ImportWizard.vue'

defineProps<{ objectCode: string; showIcon?: boolean }>()
const emit = defineEmits<{ imported: [result: ImportResultDto] }>()

const { t } = useI18n()
const open = ref(false)
</script>

<template>
  <!-- 单根节点：调用方的 v-permission 指令才能挂到组件上 -->
  <span class="import-button tw:inline-flex tw:ml-[12px]">
    <el-button :icon="showIcon ? Upload : undefined" @click="open = true">{{
      t('ui.kernel.import.wizard.entry')
    }}</el-button>
    <ImportWizard
      v-model:open="open"
      :object-code="objectCode"
      @imported="emit('imported', $event)"
    />
  </span>
</template>
