<script setup lang="ts">
import type { MenuNode } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'

import SideMenuNode from './SideMenuNode.vue'

export interface DevLink {
  path: string
  label: string
}

defineProps<{ menus: MenuNode[]; devLinks: DevLink[] }>()

const { t } = useI18n()
const route = useRoute()
const active = computed(() => route.path)
</script>

<template>
  <!-- router 模式：菜单项的 index 即路由地址 -->
  <el-menu class="side-menu" :default-active="active" router>
    <el-menu-item index="/">{{ t('common.nav.home') }}</el-menu-item>
    <SideMenuNode v-for="node in menus" :key="node.code" :node="node" />
    <el-sub-menu v-if="devLinks.length > 0" index="__dev">
      <template #title>{{ t('common.nav.dev_pages') }}</template>
      <el-menu-item v-for="link in devLinks" :key="link.path" :index="link.path">
        {{ link.label }}
      </el-menu-item>
    </el-sub-menu>
  </el-menu>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.side-menu {
  @apply tw:[border-right:none];
}
</style>
