import 'element-plus/dist/index.css'
import 'vxe-pc-ui/es/vxe-loading/style.css'
import 'vxe-pc-ui/es/vxe-tooltip/style.css'
import 'vxe-table/lib/style.css'
import './styles/index.css'

import { createAppI18n, createAuthSession } from '@mes/shared'
import ElementPlus from 'element-plus'
import { createPinia } from 'pinia'
import { createApp } from 'vue'
import { VxeLoading, VxeTooltip } from 'vxe-pc-ui'
import VxeUITable from 'vxe-table'

import { API_CLIENTS, createApiClients } from '@/platform/api/api-clients'
import { AUTH_SESSION } from '@/platform/auth/auth-context'
import { createPageRegistry } from '@/platform/module/define-module'
import { createAppRouter } from '@/router'

import AppRoot from './AppRoot.vue'
import { appModules } from './modules'

const i18n = createAppI18n()
document.title = i18n.global.t('common.app.admin_title')

// 登录会话：令牌存 localStorage（7 天免登录，PRD F-A05），生成的客户端都以 session.http 发请求
const session = createAuthSession()

const app = createApp(AppRoot)
app.use(createPinia())
app.use(i18n)
app.provide(AUTH_SESSION, session)
app.provide(API_CLIENTS, createApiClients(session.http))
app.use(createAppRouter(createPageRegistry(appModules), session))
app.use(ElementPlus)
// vxe-table 的加载遮罩与溢出提示依赖 vxe-pc-ui 的这两个组件，按需注册
app.use(VxeLoading)
app.use(VxeTooltip)
app.use(VxeUITable)
app.mount('#app')
