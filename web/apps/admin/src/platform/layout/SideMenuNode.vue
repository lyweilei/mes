<script setup lang="ts">
import type { MenuNode } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import SideMenuNode from './SideMenuNode.vue'

const props = defineProps<{ node: MenuNode }>()

const { t, te } = useI18n()

// 显示名资源键为 menu.<代码>；缺文案时退回代码，避免菜单空白
const title = computed(() => (te(props.node.titleKey) ? t(props.node.titleKey) : props.node.code))
</script>

<template>
  <el-sub-menu v-if="node.children.length > 0" :index="node.code">
    <template #title>{{ title }}</template>
    <SideMenuNode v-for="child in node.children" :key="child.code" :node="child" />
  </el-sub-menu>
  <el-menu-item v-else :index="node.route ?? node.code">{{ title }}</el-menu-item>
</template>
