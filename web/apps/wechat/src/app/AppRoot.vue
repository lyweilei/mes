<script setup lang="ts">
import { useI18n } from 'vue-i18n'

import { isEnvironmentAllowed } from '@/platform/wechat-env'

const { t } = useI18n()
const allowed = isEnvironmentAllowed()
</script>

<template>
  <van-empty v-if="!allowed" :description="t('ui.wechat.open_in_wechat')" />
  <router-view v-else />
</template>
