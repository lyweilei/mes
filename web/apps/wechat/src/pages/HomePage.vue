<script setup lang="ts">
import { onMounted } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { useShellStore } from '@/platform/shell.store'

const { t } = useI18n()
const api = useApi()
const shell = useShellStore()

onMounted(() => {
  if (shell.status === 'idle') {
    void shell.load(api)
  }
})
</script>

<template>
  <van-nav-bar :title="t('common.app.wechat_title')" />
  <van-empty v-if="shell.status === 'error'" :description="t('ui.wechat.load_failed')">
    <van-button round type="primary" size="small" @click="shell.load(api)">
      {{ t('common.action.retry') }}
    </van-button>
  </van-empty>
  <van-empty v-else :description="t('ui.wechat.home.empty')" />
</template>
