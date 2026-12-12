<script setup lang="ts">
import { useI18n } from 'vue-i18n'

// 微信授权跳转、验证码登录与免密续期由 FE-010 实现；这里只占位，让守卫有登录页可回
const { t } = useI18n()
</script>

<template>
  <van-empty :description="t('ui.wechat.login.pending')" />
</template>
