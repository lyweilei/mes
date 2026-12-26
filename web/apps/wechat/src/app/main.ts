import 'vant/lib/index.css'
import '@mes/shared/styles/theme.css'
import '@mes/shared/styles/theme-mobile.css'
import './styles/index.css'

import { createAppI18n, createApiClients, createAuthSession } from '@mes/shared'
import { createPinia } from 'pinia'
import Vant from 'vant'
import { createApp } from 'vue'

import { API_CLIENTS, AUTH_SESSION } from '@/platform/context'
import { createAppRouter } from '@/router'

import AppRoot from './AppRoot.vue'

const i18n = createAppI18n()
document.title = i18n.global.t('common.app.wechat_title')

// 登录会话与 API 客户端与后台端共用实现（@mes/shared）；令牌存 localStorage，生成的客户端都以 session.http 发请求
const session = createAuthSession()

const app = createApp(AppRoot)
app.use(createPinia())
app.use(i18n)
app.use(Vant)
app.provide(AUTH_SESSION, session)
app.provide(API_CLIENTS, createApiClients(session.http))
app.use(createAppRouter(session))
app.mount('#app')
