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
      <div class="admin-layout__brand">
        <span class="admin-layout__title">{{ t('common.app.admin_title') }}</span>
      </div>
      <SideMenu :menus="shell.menus" :dev-links="devLinks" />
      <div v-if="shell.status === 'error'" class="admin-layout__menu-error">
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
.admin-layout {
  min-height: 100vh;
}

.admin-layout__aside {
  border-right: 1px solid var(--el-border-color-light);
  background-color: var(--el-bg-color);
}

.admin-layout__brand {
  display: flex;
  align-items: center;
  height: var(--el-header-height, 60px);
  padding: 0 20px;
  border-bottom: 1px solid var(--el-border-color-light);
}

.admin-layout__title {
  font-size: var(--el-font-size-large);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.admin-layout__menu-error {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 12px 20px;
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}

.admin-layout__header {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  border-bottom: 1px solid var(--el-border-color-light);
  background-color: var(--el-bg-color);
}
</style>
