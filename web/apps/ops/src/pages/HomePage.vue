<script setup lang="ts">
import { useI18n } from 'vue-i18n'

import { useShellStore } from '@/platform/shell.store'

const { t } = useI18n()
const shell = useShellStore()
</script>

<template>
  <el-card shadow="never">
    <h2 class="home-page__title">{{ t('ui.ops.home.welcome') }}</h2>
    <p class="home-page__hint">
      {{ t(shell.isSuperAdmin ? 'ui.ops.home.hint_super_admin' : 'ui.ops.home.hint_operator') }}
    </p>
  </el-card>
</template>

<style scoped>
.home-page__title {
  margin: 0 0 8px;
  font-size: var(--el-font-size-large);
}

.home-page__hint {
  margin: 0;
  color: var(--el-text-color-secondary);
}
</style>
