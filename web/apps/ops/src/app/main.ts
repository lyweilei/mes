import 'element-plus/dist/index.css'
import '@mes/shared/styles/theme.css'
import './styles/index.css'

import {
  createAppI18n,
  createAuthSession,
  createOpsApiClients,
  createStorageTokenStore,
  OPS_AUTH_ENDPOINTS,
} from '@mes/shared'
import ElementPlus from 'element-plus'
import { createPinia } from 'pinia'
import { createApp } from 'vue'

import { API_CLIENTS, AUTH_SESSION } from '@/platform/context'
import { useShellStore } from '@/platform/shell.store'
import { createAppRouter } from '@/router'

import AppRoot from './AppRoot.vue'

const i18n = createAppI18n()
document.title = i18n.global.t('common.app.ops_title')

// 运营后台是独立的鉴权域（ADR 0073 #2）：令牌端点、授权类型与存储键都与租户端分开，
// 同一浏览器里租户端与运营端的登录互不影响
const storage = globalThis.localStorage
const session = createAuthSession({
  endpoints: OPS_AUTH_ENDPOINTS,
  storage,
  tokenStore: createStorageTokenStore(storage, 'mes.ops.session'),
})
const api = createOpsApiClients(session.http)

const pinia = createPinia()
const app = createApp(AppRoot)
app.use(pinia)
app.use(i18n)
app.use(ElementPlus)
app.provide(AUTH_SESSION, session)
app.provide(API_CLIENTS, api)
app.use(
  createAppRouter(session, {
    async load() {
      const shell = useShellStore(pinia)
      if (shell.status === 'idle' || shell.status === 'error') {
        await shell.load(api)
      }
      return shell.status === 'ready' ? shell.isSuperAdmin : null
    },
    reset: () => useShellStore(pinia).reset(),
  }),
)
app.mount('#app')
