<script setup lang="ts">
import { useI18n } from 'vue-i18n'

import { useShellStore } from '@/platform/shell.store'

const { t } = useI18n()
const shell = useShellStore()
</script>

<template>
  <el-card shadow="never">
    <h2 class="home-page__title tw:m-[0_0_8px] tw:text-ui-lg">{{ t('ui.ops.home.welcome') }}</h2>
    <p class="home-page__hint tw:m-0 tw:text-muted">
      {{ t(shell.isSuperAdmin ? 'ui.ops.home.hint_super_admin' : 'ui.ops.home.hint_operator') }}
    </p>
  </el-card>
</template>
