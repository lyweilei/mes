<script setup lang="ts">
import { computed, onMounted } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'

import { useApi } from '@/platform/api/api-clients'
import { useAuthSession } from '@/platform/auth/auth-context'
import TaskCenter from '@/platform/jobs/TaskCenter.vue'
import { useJobStore } from '@/platform/jobs/job.store'
import MessageBell from '@/platform/messages/MessageBell.vue'
import { useMessageStore } from '@/platform/messages/message.store'
import { LOGIN_ROUTE_NAME } from '@/router/auth-guard'

import { useShellStore } from './shell.store'
import SideMenu, { type DevLink } from './SideMenu.vue'
import UserMenu from './UserMenu.vue'

const { t } = useI18n()
const router = useRouter()
const api = useApi()
const session = useAuthSession()
const shell = useShellStore()

// 开发页（只在开发环境登记，见 router/index.ts）单独成组，便于联调
const devLinks = computed<DevLink[]>(() =>
  router
    .getRoutes()
    .filter((r) => r.path.startsWith('/dev/'))
    .map((r) => ({ path: r.path, label: r.path.slice('/dev/'.length) })),
)

async function load(): Promise<void> {
  await shell.load(api)
}

// 菜单路由在进入页面前由路由守卫装配（router/dynamic-routes.ts）；重试成功后重走一遍守卫
async function retry(): Promise<void> {
  await load()
  if (shell.status === 'ready') {
    // 地址不变，需要 force 才会重走守卫
    await router.replace({
      path: router.currentRoute.value.path,
      query: router.currentRoute.value.query,
      hash: router.currentRoute.value.hash,
      force: true,
    })
  }
}

async function logout(): Promise<void> {
  await session.signOut()
  shell.reset()
  useMessageStore().reset()
  useJobStore().reset()
  await router.replace({ name: LOGIN_ROUTE_NAME })
}

// 守卫通常已经加载过；没有加载（如首次进入即失败）才在此加载
onMounted(() => {
  if (shell.status === 'idle') {
    void load()
  }
})
</script>

<template>
  <el-container class="admin-layout">
    <el-aside class="admin-layout__aside" width="220px">
      <div
        class="admin-layout__brand tw:flex tw:items-center tw:h-[var(--el-header-height,_60px)] tw:p-[0_20px] tw:[border-bottom:1px_solid_var(--el-border-color-light)]"
      >
        <span class="admin-layout__title tw:text-ui-lg tw:font-semibold tw:text-heading">{{
          t('common.app.admin_title')
        }}</span>
      </div>
      <SideMenu :menus="shell.menus" :dev-links="devLinks" />
      <div
        v-if="shell.status === 'error'"
        class="admin-layout__menu-error tw:flex tw:items-center tw:gap-[8px] tw:p-[12px_20px] tw:text-ui-sm tw:text-muted"
      >
        <span>{{ t('common.nav.menu_load_failed') }}</span>
        <el-button link type="primary" @click="retry">{{ t('common.action.retry') }}</el-button>
      </div>
    </el-aside>
    <el-container>
      <el-header class="admin-layout__header">
        <TaskCenter />
        <MessageBell />
        <UserMenu :user="shell.user" @logout="logout" @profile="router.push({ name: 'profile' })" />
      </el-header>
      <el-main>
        <router-view :key="shell.viewNonce" />
      </el-main>
    </el-container>
  </el-container>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.admin-layout {
  @apply tw:min-h-screen;
}

.admin-layout__aside {
  @apply tw:[border-right:1px_solid_var(--el-border-color-light)] tw:bg-surface;
}

.admin-layout__header {
  @apply tw:flex tw:items-center tw:justify-end tw:[border-bottom:1px_solid_var(--el-border-color-light)] tw:bg-surface;
}
</style>
