<script setup lang="ts">
import { House, Search, Tools } from '@element-plus/icons-vue'
import type { MenuNode } from '@mes/api-client'
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'

import SideMenuNode from './SideMenuNode.vue'

export interface DevLink {
  path: string
  label: string
}

const props = defineProps<{ menus: MenuNode[]; devLinks: DevLink[] }>()

const { t, te } = useI18n()
const route = useRoute()
const active = computed(() => route.path)
const keyword = ref('')
const searchInput = ref<{ focus: () => void; select: () => void } | null>(null)

// 快捷键 win+shift+f 聚焦搜索框（Windows 键即 metaKey；部分系统会抢占该组合，同时支持 ctrl+shift+f）
function onShortcut(event: KeyboardEvent): void {
  if ((event.metaKey || event.ctrlKey) && event.shiftKey && event.key.toLowerCase() === 'f') {
    event.preventDefault()
    searchInput.value?.focus()
    searchInput.value?.select()
  }
}
onMounted(() => window.addEventListener('keydown', onShortcut))
onBeforeUnmount(() => window.removeEventListener('keydown', onShortcut))

function titleOf(node: MenuNode): string {
  return te(node.titleKey) ? t(node.titleKey) : node.code
}

// 按显示名过滤：命中分组名则保留整组，否则只保留命中的子项
function filterNodes(nodes: MenuNode[], kw: string): MenuNode[] {
  return nodes.flatMap((node) => {
    if (titleOf(node).toLowerCase().includes(kw)) return [node]
    const children = filterNodes(node.children, kw)
    return children.length > 0 ? [{ ...node, children }] : []
  })
}

const kw = computed(() => keyword.value.trim().toLowerCase())
const visibleMenus = computed(() => (kw.value ? filterNodes(props.menus, kw.value) : props.menus))
const visibleDevLinks = computed(() =>
  kw.value
    ? props.devLinks.filter((l) => l.label.toLowerCase().includes(kw.value))
    : props.devLinks,
)
const showHome = computed(() => !kw.value || t('common.nav.home').toLowerCase().includes(kw.value))
</script>

<template>
  <div class="side-menu-wrap">
    <el-input
      ref="searchInput"
      v-model="keyword"
      class="side-menu-search"
      :prefix-icon="Search"
      :placeholder="t('common.nav.search_placeholder')"
      clearable
    />
    <!-- router 模式：菜单项的 index 即路由地址 -->
    <el-menu class="side-menu" :default-active="active" router>
      <el-menu-item v-if="showHome" index="/">
        <el-icon><House /></el-icon>
        <span>{{ t('common.nav.home') }}</span>
      </el-menu-item>
      <SideMenuNode v-for="node in visibleMenus" :key="node.code" :node="node" top />
      <el-sub-menu v-if="visibleDevLinks.length > 0" index="__dev">
        <template #title>
          <el-icon><Tools /></el-icon>
          <span>{{ t('common.nav.dev_pages') }}</span>
        </template>
        <el-menu-item v-for="link in visibleDevLinks" :key="link.path" :index="link.path">
          {{ link.label }}
        </el-menu-item>
      </el-sub-menu>
    </el-menu>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.side-menu-wrap {
  @apply tw:p-[0_8px_12px];
}

.side-menu-search {
  @apply tw:mb-[8px];
  --el-input-bg-color: var(--mes-side-bg-hover);
  --el-input-border-color: transparent;
  --el-input-hover-border-color: transparent;
  --el-input-text-color: var(--mes-side-text);
}

.side-menu {
  @apply tw:[border-right:none];
  --el-menu-bg-color: transparent;
  --el-menu-text-color: var(--mes-side-text);
  --el-menu-hover-bg-color: var(--mes-side-bg-hover);
  --el-menu-active-color: var(--mes-side-text-active);
  --el-menu-item-height: 44px;
  --el-menu-sub-item-height: 40px;
}

.side-menu :deep(.el-menu-item),
.side-menu :deep(.el-sub-menu__title) {
  @apply tw:rounded-[6px];
}

/* 展开的分组：深一层底色，选中项 #000 + 品牌绿字 */
.side-menu :deep(.el-sub-menu.is-opened > .el-menu) {
  background: var(--mes-side-bg-hover);
  @apply tw:rounded-[6px] tw:p-[4px];
}

.side-menu :deep(.el-menu-item.is-active) {
  background: var(--mes-side-bg-active);
  color: var(--mes-side-text-active);
  @apply tw:font-semibold;
}
</style>
