<script setup lang="ts">
// 导入向导的结果面板（FE-303）：试导入 / 正式导入的行数汇总、失败提示与错误回执下载入口。
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import type { ImportMode, ImportResultDto } from './import-result'

const props = defineProps<{
  result: ImportResultDto
  mode: ImportMode
  hasReceipt: boolean
  downloading: boolean
}>()
defineEmits<{ downloadReceipt: [] }>()

const { t } = useI18n()

const alertType = computed(() => {
  if (props.result.failed === 0) {
    return 'success'
  }
  return props.result.committed || props.result.dryRun ? 'warning' : 'error'
})
const alertTitle = computed(() => {
  if (props.result.dryRun) {
    return t('ui.kernel.import.wizard.dry_run_done')
  }
  return t(
    props.result.committed
      ? 'ui.kernel.import.wizard.committed'
      : 'ui.kernel.import.wizard.not_committed',
  )
})
</script>

<template>
  <div class="import-result">
    <el-alert :type="alertType" show-icon :closable="false" :title="alertTitle" />
    <el-descriptions :column="3" border>
      <el-descriptions-item :label="t('ui.kernel.import.wizard.total')">
        {{ result.total }}
      </el-descriptions-item>
      <el-descriptions-item
        :label="
          result.dryRun
            ? t('ui.kernel.import.wizard.passed')
            : t('ui.kernel.import.wizard.succeeded')
        "
      >
        {{ result.succeeded }}
      </el-descriptions-item>
      <el-descriptions-item :label="t('ui.kernel.import.wizard.failed')">
        {{ result.failed }}
      </el-descriptions-item>
    </el-descriptions>
    <p v-if="result.dryRun && result.failed > 0" class="import-result__hint">
      {{
        t(
          mode === 'all'
            ? 'ui.kernel.import.wizard.fix_all'
            : 'ui.kernel.import.wizard.fix_partial',
        )
      }}
    </p>
    <el-button
      v-if="hasReceipt"
      class="import-result__receipt"
      :loading="downloading"
      @click="$emit('downloadReceipt')"
    >
      {{ t('ui.kernel.import.wizard.download_receipt') }}
    </el-button>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.import-result {
  @apply tw:flex tw:flex-col tw:gap-[12px];
}

.import-result__hint {
  @apply tw:m-0 tw:text-muted tw:text-[length:13px];
}

.import-result__receipt {
  @apply tw:self-start;
}
</style>
