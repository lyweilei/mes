<script setup lang="ts">
// 状态动作按钮（FE-201，F-K05）：按单据当前状态与当前用户权限显示流转动作。
// 动作清单来自后端（状态机 + 功能权限），再按前端权限仓库过滤一次；显示名取资源键 action.{对象代码}.{动作}。
// 只显示父页面声明了处理方式的动作（`handled`），点击时抛出 `run`，确认框 / 调接口由页面负责；真正的拦截在后端。
import type { AvailableAction } from '@mes/api-client'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { usePermissionStore } from '@/platform/permission/permission.store'

import type { ActionsLoader } from './state-actions'

const props = withDefaults(
  defineProps<{
    objectCode: string
    /** 当前状态；变化时重新取动作 */
    state: string
    /** 取动作的函数；列表页用 `createActionsCache` 包一层避免逐行请求 */
    load: ActionsLoader
    /** 页面能处理的动作代码；缺省显示全部 */
    handled?: readonly string[]
    /** 需要强调为危险操作的动作代码 */
    dangerous?: readonly string[]
    buttonType?: 'link' | 'default'
  }>(),
  { handled: undefined, dangerous: () => [], buttonType: 'link' },
)

const emit = defineEmits<{ run: [action: string] }>()

const { t } = useI18n()
const permissions = usePermissionStore()
const actions = ref<AvailableAction[]>([])
let token = 0
let failed = false

async function refresh(): Promise<void> {
  const current = ++token
  try {
    const result = await props.load()
    if (current === token) {
      actions.value = result
      failed = false
    }
  } catch {
    // 动作清单取不到时不显示动作按钮，不打断页面；后端仍会兜底校验
    if (current === token) {
      actions.value = []
      failed = true
    }
  }
}

watch(() => [props.objectCode, props.state], refresh, { immediate: true })
// 上次加载失败时，父页面重新渲染（如列表刷新）换了 load 函数就重试；成功过的不重复请求
watch(
  () => props.load,
  () => {
    if (failed) {
      void refresh()
    }
  },
)

const visible = computed(() =>
  actions.value.filter(
    (item) =>
      permissions.can(item.permissionCode) &&
      (props.handled === undefined || props.handled.includes(item.action)),
  ),
)

defineExpose({ refresh })
</script>

<template>
  <template v-for="item in visible" :key="item.action">
    <el-button
      :link="buttonType === 'link'"
      :type="dangerous.includes(item.action) ? 'warning' : 'primary'"
      :data-action="item.action"
      @click="emit('run', item.action)"
    >
      {{ t(`action.${objectCode}.${item.action}`) }}
    </el-button>
  </template>
</template>
