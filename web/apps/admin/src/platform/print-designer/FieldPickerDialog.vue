<script setup lang="ts">
// 字段选择弹窗（FE-322）：数据源 → 字段树，引用字段可展开到被引用对象的字段；点叶子即选中并关闭。
import type { FieldType } from '@mes/api-client'
import type { ElTree } from 'element-plus'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import type { FieldNode } from './field-tree'

const props = defineProps<{ nodes: readonly FieldNode[] }>()
const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ pick: [key: string, type: FieldType | undefined] }>()

const { t } = useI18n()
const keyword = ref('')
const tree = ref<InstanceType<typeof ElTree> | null>(null)
watch(keyword, (value) => tree.value?.filter(value))

const filter = (value: unknown, data: unknown): boolean => {
  const text = String(value ?? '')
  const node = data as FieldNode
  return !text || node.label.includes(text) || (node.key?.includes(text) ?? false)
}

const data = computed(() => [...props.nodes])

function pick(node: FieldNode): void {
  if (!node.key) {
    return
  }
  emit('pick', node.key, node.type)
  visible.value = false
}
</script>

<template>
  <el-dialog
    v-model="visible"
    :title="t('ui.kernel.print_designer.pick_field')"
    width="420px"
    append-to-body
    destroy-on-close
  >
    <el-input
      v-model="keyword"
      clearable
      :placeholder="t('ui.kernel.print_designer.pick_search')"
      data-test="field-search"
    />
    <el-tree
      ref="tree"
      class="tw:mt-ui-sm tw:max-h-[360px] tw:overflow-auto"
      :data="data"
      node-key="id"
      default-expand-all
      :filter-node-method="filter"
      :props="{ label: 'label', children: 'children' }"
      @node-click="pick"
    >
      <template #default="{ data: node }">
        <span :class="{ 'tw:text-muted': !node.key }" :data-field="node.key">{{ node.label }}</span>
      </template>
    </el-tree>
    <el-empty v-if="data.length === 0" :description="t('ui.kernel.print_designer.pick_empty')" />
  </el-dialog>
</template>
