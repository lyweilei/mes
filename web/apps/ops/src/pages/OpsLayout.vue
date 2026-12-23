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
      <div class="ops-layout__brand">
        <span class="ops-layout__title">{{ t('common.app.ops_title') }}</span>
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
          <span class="ops-layout__user">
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
.ops-layout {
  min-height: 100vh;
}

.ops-layout__aside {
  border-right: 1px solid var(--el-border-color-light);
  background-color: var(--el-bg-color);
}

.ops-layout__brand {
  display: flex;
  align-items: center;
  height: var(--el-header-height, 60px);
  padding: 0 20px;
  border-bottom: 1px solid var(--el-border-color-light);
}

.ops-layout__title {
  font-size: var(--el-font-size-large);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.ops-layout__menu {
  border-right: none;
}

.ops-layout__header {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  border-bottom: 1px solid var(--el-border-color-light);
  background-color: var(--el-bg-color);
}

.ops-layout__load-error {
  margin-bottom: 16px;
}

.ops-layout__user {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  cursor: pointer;
  color: var(--el-text-color-regular);
}
</style>
