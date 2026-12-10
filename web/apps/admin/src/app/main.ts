import 'element-plus/dist/index.css'
import 'vxe-table/lib/style.css'
import './styles/index.css'

import { createAppI18n } from '@mes/shared'
import ElementPlus from 'element-plus'
import { createPinia } from 'pinia'
import { createApp } from 'vue'
import VxeUITable from 'vxe-table'

import { createPageRegistry } from '@/platform/module/define-module'
import { createAppRouter } from '@/router'

import AppRoot from './AppRoot.vue'
import { appModules } from './modules'

const i18n = createAppI18n()
document.title = i18n.global.t('common.app.admin_title')

const app = createApp(AppRoot)
app.use(createPinia())
app.use(i18n)
app.use(createAppRouter(createPageRegistry(appModules)))
app.use(ElementPlus)
app.use(VxeUITable)
app.mount('#app')
