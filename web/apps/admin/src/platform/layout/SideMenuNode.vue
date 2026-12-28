<script setup lang="ts">
import { Files, Menu as MenuIcon, Setting } from '@element-plus/icons-vue'
import type { MenuNode } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import SideMenuNode from './SideMenuNode.vue'

const props = defineProps<{ node: MenuNode; top?: boolean }>()

const { t, te } = useI18n()

// 显示名资源键为 menu.<代码>；缺文案时退回代码，避免菜单空白
const title = computed(() => (te(props.node.titleKey) ? t(props.node.titleKey) : props.node.code))

// 一级菜单图标按代码前缀匹配，未匹配的用通用图标
const icon = computed(() => {
  const code = props.node.code
  if (code.startsWith('basedata')) return Files
  if (code.startsWith('system') || code.startsWith('kernel')) return Setting
  return MenuIcon
})
</script>

<template>
  <el-sub-menu v-if="node.children.length > 0" :index="node.code">
    <template #title>
      <el-icon v-if="top"><component :is="icon" /></el-icon>
      <span>{{ title }}</span>
    </template>
    <SideMenuNode v-for="child in node.children" :key="child.code" :node="child" />
  </el-sub-menu>
  <el-menu-item v-else :index="node.route ?? node.code">
    <el-icon v-if="top"><component :is="icon" /></el-icon>
    <span>{{ title }}</span>
  </el-menu-item>
</template>
