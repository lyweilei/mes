<script setup lang="ts">
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
</script>

<template>
  <div class="tab-layout">
    <main class="tab-layout__main tw:min-h-screen tw:bg-[color:var(--van-background)]">
      <router-view />
    </main>
    <van-tabbar route fixed placeholder safe-area-inset-bottom>
      <van-tabbar-item replace to="/" icon="home-o">{{ t('common.nav.home') }}</van-tabbar-item>
      <van-tabbar-item replace to="/mine" icon="user-o">
        {{ t('ui.wechat.nav.mine') }}
      </van-tabbar-item>
    </van-tabbar>
  </div>
</template>
