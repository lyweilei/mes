<script setup lang="ts">
import type { MenuNode } from '@mes/api-client'
import { computed, defineAsyncComponent, onMounted } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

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

// 打印模板按钮连同其对话框、设计器较重，外壳不同步背这份体积
const PrintTemplateButton = defineAsyncComponent(
  () => import('@/platform/print-templates/PrintTemplateButton.vue'),
)

const { t, te } = useI18n()
const router = useRouter()
const route = useRoute()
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

// 面包屑：按当前路由在菜单树中找到叶子，取其各级显示名；找不到（开发页、个人中心等）只显示末级
function titleOf(node: { titleKey: string; code: string }): string {
  return te(node.titleKey) ? t(node.titleKey) : node.code
}

function findTrail(nodes: MenuNode[], path: string): string[] | null {
  for (const node of nodes) {
    if (node.children.length === 0) {
      if (node.route === path) return [titleOf(node)]
    } else {
      const sub = findTrail(node.children, path)
      if (sub) return [titleOf(node), ...sub]
    }
  }
  return null
}

const breadcrumb = computed<string[]>(() => {
  const path = route.path
  if (path === '/') return [t('common.nav.home')]
  const trail = findTrail(shell.menus, path)
  if (trail) return trail
  if (path.startsWith('/dev/')) return [t('common.nav.dev_pages'), path.slice('/dev/'.length)]
  return []
})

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
    <el-aside class="admin-layout__aside" width="var(--mes-side-width)">
      <div
        class="admin-layout__brand tw:flex tw:items-center tw:h-[var(--el-header-height,_60px)] tw:p-[0_20px] tw:[border-bottom:1px_solid_var(--mes-side-bg-hover)]"
      >
        <span class="admin-layout__title tw:text-ui-base tw:font-semibold tw:text-white">{{
          shell.user?.factoryName || t('common.app.admin_title')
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
        <el-breadcrumb class="admin-layout__breadcrumb" separator=">">
          <el-breadcrumb-item v-for="(name, index) in breadcrumb" :key="index">{{
            name
          }}</el-breadcrumb-item>
        </el-breadcrumb>
        <div class="admin-layout__tools tw:flex tw:items-center tw:gap-[12px]">
          <PrintTemplateButton :object-code="route.meta.printObject ?? null" />
          <TaskCenter />
          <MessageBell />
          <span class="admin-layout__divider" />
          <UserMenu
            :user="shell.user"
            @logout="logout"
            @profile="router.push({ name: 'profile' })"
          />
        </div>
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
  @apply tw:overflow-y-auto;
  background: var(--mes-side-bg);
}

.admin-layout__header {
  --el-header-height: 50px;
  @apply tw:flex tw:items-center tw:justify-between tw:p-[0_20px] tw:[border-bottom:1px_solid_var(--el-border-color-light)] tw:bg-surface;
}

.admin-layout__breadcrumb {
  @apply tw:text-ui-base;
}

/* 面包屑末级（当前页）加粗 */
.admin-layout__breadcrumb :deep(.el-breadcrumb__item:last-child .el-breadcrumb__inner) {
  @apply tw:font-medium tw:text-heading;
}

.admin-layout__divider {
  @apply tw:h-[16px] tw:w-px tw:bg-[var(--el-border-color-light)];
}
</style>
