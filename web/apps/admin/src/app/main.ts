import 'element-plus/dist/index.css'
import '@mes/shared/styles/theme.css'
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

import { REFERENCE_LOOKUP, type ReferenceLookup } from '@/platform/schema-table/types'
import { API_CLIENTS, createApiClients } from '@/platform/api/api-clients'
import { AUTH_SESSION } from '@/platform/auth/auth-context'
import { useJobStore } from '@/platform/jobs/job.store'
import { useMessageStore } from '@/platform/messages/message.store'
import { useShellStore } from '@/platform/layout/shell.store'
import { vPermission } from '@/platform/directives/permission'
import { createPageRegistry, createPrintObjectMap } from '@/platform/module/define-module'
import { createAppRouter } from '@/router'

import AppRoot from './AppRoot.vue'
import { appModules } from './modules'

const i18n = createAppI18n()
document.title = i18n.global.t('common.app.admin_title')

// 登录会话：令牌存 localStorage（7 天免登录，PRD F-A05），生成的客户端都以 session.http 发请求
const session = createAuthSession()

const api = createApiClients(session.http)
const pinia = createPinia()
const app = createApp(AppRoot)
app.use(pinia)
app.directive('permission', vPermission)
app.use(i18n)
app.provide(AUTH_SESSION, session)
app.provide(API_CLIENTS, api)
app.provide(REFERENCE_LOOKUP, api.lookup as ReferenceLookup)
app.use(
  createAppRouter(
    createPageRegistry(appModules),
    session,
    undefined,
    {
      // 外壳数据（用户、菜单、权限）在路由守卫里先加载；失败时放行，由菜单区提示重试
      async load() {
        const shell = useShellStore(pinia)
        if (shell.status === 'idle') {
          await shell.load(api)
        }
        return shell.status === 'ready' ? shell.menus : null
      },
      reset: () => {
        useShellStore(pinia).reset()
        // 会话过期后同一标签页可能换人登录，上一个账号的消息不能留下
        useMessageStore(pinia).reset()
        useJobStore(pinia).reset()
      },
    },
    createPrintObjectMap(appModules),
  ),
)
app.use(ElementPlus)
// vxe-table 的加载遮罩与溢出提示依赖 vxe-pc-ui 的这两个组件，按需注册
app.use(VxeLoading)
app.use(VxeTooltip)
app.use(VxeUITable)
app.mount('#app')
