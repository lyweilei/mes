<script setup lang="ts">
import { computed, onMounted } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'

import { LOGIN_ROUTE_NAME } from '@/router'
import { useApi, useAuthSession } from '@/platform/context'
import { useShellStore } from '@/platform/shell.store'

const { t } = useI18n()
const api = useApi()
const session = useAuthSession()
const shell = useShellStore()
const router = useRouter()

/** 手机号打码显示：138****8000 */
const phone = computed(() => {
  const value = shell.user?.phone ?? ''
  return /^\d{11}$/.test(value) ? `${value.slice(0, 3)}****${value.slice(7)}` : value
})

async function logout(): Promise<void> {
  await session.signOut()
  shell.reset()
  await router.replace({ name: LOGIN_ROUTE_NAME })
}

onMounted(() => {
  if (shell.status === 'idle') {
    void shell.load(api)
  }
})
</script>

<template>
  <van-nav-bar :title="t('ui.wechat.nav.mine')" />
  <van-cell-group inset>
    <van-cell :title="t('ui.wechat.mine.phone')" :value="phone" />
  </van-cell-group>
  <div class="mine__logout">
    <van-button block round type="danger" plain @click="logout">
      {{ t('common.action.logout') }}
    </van-button>
  </div>
</template>

<style scoped>
.mine__logout {
  margin: var(--van-padding-lg);
}
</style>
