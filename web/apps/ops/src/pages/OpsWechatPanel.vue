<script setup lang="ts">
// 微信扫码登录（开放平台网站应用）：向后端取二维码参数（含 state），用微信官方 wxLogin.js 渲染二维码；
// 扫码后微信把 code + state 回调到 /login/wechat（WechatCallbackPage），由后端换 openid 登录。
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'

import { errorText } from '@/platform/errors'

const WX_LOGIN_SCRIPT = 'https://res.wx.qq.com/connect/zh_CN/htmledition/js/wxLogin.js'

declare global {
  interface Window {
    WxLogin?: new (options: Record<string, unknown>) => unknown
  }
}

const emit = defineEmits<{ error: [message: string] }>()
const { t } = useI18n()
const api = useApi()
const loading = ref(true)
const failed = ref(false)

function loadScript(): Promise<void> {
  if (window.WxLogin) {
    return Promise.resolve()
  }
  return new Promise((resolve, reject) => {
    const script = document.createElement('script')
    script.src = WX_LOGIN_SCRIPT
    script.onload = () => resolve()
    script.onerror = () => reject(new TypeError('wxLogin.js load failed'))
    document.head.append(script)
  })
}

async function render(): Promise<void> {
  loading.value = true
  failed.value = false
  try {
    const [info] = await Promise.all([api.auth.getOperatorWechatAuthorize(), loadScript()])
    new window.WxLogin!({
      self_redirect: false,
      id: 'ops-wechat-login-container',
      appid: info.appId,
      scope: info.scope,
      redirect_uri: encodeURIComponent(info.redirectUri),
      state: info.state,
    })
  } catch (error) {
    failed.value = true
    emit('error', errorText(error, t))
  } finally {
    loading.value = false
  }
}

onMounted(render)
</script>

<template>
  <div class="ops-wechat-panel">
    <el-button v-if="failed" class="ops-wechat-panel__retry" link type="primary" @click="render">
      {{ t('ui.auth.wechat.retry') }}
    </el-button>
    <p v-else-if="loading" class="ops-wechat-panel__hint tw:text-muted">
      {{ t('ui.auth.wechat.loading') }}
    </p>
    <p v-else class="ops-wechat-panel__hint tw:text-muted">{{ t('ui.auth.wechat.hint') }}</p>
    <div id="ops-wechat-login-container" class="ops-wechat-panel__qr" />
  </div>
</template>

<style scoped>
@reference '../app/styles/index.css';

.ops-wechat-panel {
  @apply tw:min-h-[320px] tw:text-center;
}
</style>
