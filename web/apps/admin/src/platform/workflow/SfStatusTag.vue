<script setup lang="ts">
// 状态标签（FE-201，F-K05）：显示名取资源键 state.{对象代码}.{状态}，缺失时回退为状态代码本身。
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { stateTagType, type StateTagType } from './state-actions'

const props = defineProps<{
  objectCode: string
  state: string
  /** 覆盖默认配色：状态代码 → 标签类型 */
  types?: Readonly<Record<string, StateTagType>>
}>()

const { t, te } = useI18n()
const key = computed(() => `state.${props.objectCode}.${props.state}`)
const label = computed(() => (te(key.value) ? t(key.value) : props.state))
</script>

<template>
  <el-tag :type="stateTagType(state, types)" size="small" disable-transitions>{{ label }}</el-tag>
</template>
