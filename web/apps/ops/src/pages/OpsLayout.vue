<script setup lang="ts">
import { ArrowDown, User } from '@element-plus/icons-vue'
import { computed, onMounted } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

import { useApi, useAuthSession } from '@/platform/context'
import { useShellStore } from '@/platform/shell.store'
import {
  ACCOUNTS_ROUTE_NAME,
  CONFIG_PACKAGES_ROUTE_NAME,
  HOME_ROUTE_NAME,
  PASSWORD_ROUTE_NAME,
  LOGIN_ROUTE_NAME,
  TENANTS_ROUTE_NAME,
  USAGE_ROUTE_NAME,
} from '@/router'

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const api = useApi()
const session = useAuthSession()
const shell = useShellStore()

/** 手机号中间四位打码显示，如 138****8000 */
const displayName = computed(() => {
  const operator = shell.operator
  return operator
    ? operator.name || operator.phone.replace(/^(\d{3})\d{4}(\d{4})$/, '$1****$2')
    : ''
})

const activeMenu = computed(() => String(route.name ?? HOME_ROUTE_NAME))

function onCommand(command: string): void {
  if (command === 'password') {
    void router.push({ name: PASSWORD_ROUTE_NAME })
  } else {
    void logout()
  }
}

async function logout(): Promise<void> {
  await session.signOut()
  shell.reset()
  await router.replace({ name: LOGIN_ROUTE_NAME })
}

async function retry(): Promise<void> {
  await shell.load(api)
}

// 守卫只为超级管理员页面加载账号；其余页面进来后在此加载
onMounted(() => {
  if (shell.status === 'idle') {
    void shell.load(api)
  }
})
</script>

<template>
  <el-container class="ops-layout">
    <el-aside class="ops-layout__aside" width="220px">
      <div
        class="ops-layout__brand tw:flex tw:items-center tw:h-[var(--el-header-height,_60px)] tw:p-[0_20px] tw:[border-bottom:1px_solid_var(--el-border-color-light)]"
      >
        <span class="ops-layout__title tw:text-ui-lg tw:font-semibold tw:text-heading">{{
          t('common.app.ops_title')
        }}</span>
      </div>
      <el-menu class="ops-layout__menu" :default-active="activeMenu" router>
        <el-menu-item :index="HOME_ROUTE_NAME" :route="{ name: HOME_ROUTE_NAME }">
          {{ t('common.nav.home') }}
        </el-menu-item>
        <el-menu-item :index="TENANTS_ROUTE_NAME" :route="{ name: TENANTS_ROUTE_NAME }">
          {{ t('ui.ops.nav.tenants') }}
        </el-menu-item>
        <el-menu-item
          :index="CONFIG_PACKAGES_ROUTE_NAME"
          :route="{ name: CONFIG_PACKAGES_ROUTE_NAME }"
        >
          {{ t('ui.ops.nav.config_packages') }}
        </el-menu-item>
        <el-menu-item :index="USAGE_ROUTE_NAME" :route="{ name: USAGE_ROUTE_NAME }">
          {{ t('ui.ops.nav.usage') }}
        </el-menu-item>
        <el-menu-item
          v-if="shell.isSuperAdmin"
          :index="ACCOUNTS_ROUTE_NAME"
          :route="{ name: ACCOUNTS_ROUTE_NAME }"
        >
          {{ t('ui.ops.nav.accounts') }}
        </el-menu-item>
      </el-menu>
    </el-aside>
    <el-container>
      <el-header class="ops-layout__header">
        <el-dropdown trigger="click" @command="onCommand">
          <span
            class="ops-layout__user tw:inline-flex tw:items-center tw:gap-[8px] tw:cursor-pointer tw:text-body"
          >
            <el-avatar :size="28" :icon="User" />
            <span>{{ displayName }}</span>
            <el-icon><ArrowDown /></el-icon>
          </span>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item class="ops-layout__password" command="password">
                {{ t('ui.auth.password.change') }}
              </el-dropdown-item>
              <el-dropdown-item class="ops-layout__logout" command="logout">
                {{ t('common.action.logout') }}
              </el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
      </el-header>
      <el-main>
        <el-alert
          v-if="shell.status === 'error'"
          class="ops-layout__load-error"
          type="warning"
          :title="t('ui.ops.shell.load_failed')"
          :closable="false"
          show-icon
        >
          <el-button class="ops-layout__retry" link type="primary" @click="retry">
            {{ t('common.action.retry') }}
          </el-button>
        </el-alert>
        <router-view />
      </el-main>
    </el-container>
  </el-container>
</template>

<style scoped>
@reference '../app/styles/index.css';

.ops-layout {
  @apply tw:min-h-screen;
}

.ops-layout__aside {
  @apply tw:[border-right:1px_solid_var(--el-border-color-light)] tw:bg-surface;
}

.ops-layout__menu {
  @apply tw:[border-right:none];
}

.ops-layout__header {
  @apply tw:flex tw:items-center tw:justify-end tw:[border-bottom:1px_solid_var(--el-border-color-light)] tw:bg-surface;
}

.ops-layout__load-error {
  @apply tw:mb-[16px];
}
</style>
