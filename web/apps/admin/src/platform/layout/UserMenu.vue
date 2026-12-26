<script setup lang="ts">
import { ArrowDown, User } from '@element-plus/icons-vue'
import type { CurrentUser } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { maskPhone } from './user-display'

const props = defineProps<{ user: CurrentUser | null }>()
const emit = defineEmits<{ logout: []; profile: [] }>()

const { t } = useI18n()

// 姓名在基础资料【用户】（BE-102）就绪后显示；目前显示打码的登录手机号
const displayName = computed(() => (props.user ? maskPhone(props.user.phone) : ''))

function onCommand(command: string): void {
  if (command === 'logout') {
    emit('logout')
  } else if (command === 'profile') {
    emit('profile')
  }
}
</script>

<template>
  <el-dropdown trigger="click" @command="onCommand">
    <span
      class="user-menu__trigger tw:inline-flex tw:items-center tw:gap-[8px] tw:cursor-pointer tw:text-body"
    >
      <el-avatar :size="28" :icon="User" />
      <span class="user-menu__name tw:text-ui-base">{{ displayName }}</span>
      <el-icon><ArrowDown /></el-icon>
    </span>
    <template #dropdown>
      <el-dropdown-menu>
        <el-dropdown-item class="user-menu__profile" command="profile">
          {{ t('common.nav.profile') }}
        </el-dropdown-item>
        <el-dropdown-item class="user-menu__logout" command="logout">
          {{ t('common.action.logout') }}
        </el-dropdown-item>
      </el-dropdown-menu>
    </template>
  </el-dropdown>
</template>
