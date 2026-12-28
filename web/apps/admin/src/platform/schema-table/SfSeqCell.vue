<script setup lang="ts">
/** 序号单元格：默认显示序号，鼠标悬停所在行或已勾选时变为勾选框（样式的悬停条件见 SfTable） */
defineProps<{ no: number; checked: boolean }>()
const emit = defineEmits<{ change: [checked: boolean] }>()
</script>

<template>
  <div class="sf-seq" :class="{ 'is-checked': checked }">
    <span class="sf-seq__no">{{ no }}</span>
    <el-checkbox
      class="sf-seq__box"
      :model-value="checked"
      @change="emit('change', Boolean($event))"
    />
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.sf-seq {
  @apply tw:flex tw:items-center tw:justify-center;
}

.sf-seq__box {
  @apply tw:hidden;
}

.sf-seq.is-checked .sf-seq__no {
  @apply tw:hidden;
}

.sf-seq.is-checked .sf-seq__box {
  @apply tw:inline-flex;
}
</style>

<style>
/* 悬停行：序号换成勾选框（vxe-table 的行在组件外部，不能用 scoped） */
.vxe-body--row:hover .sf-seq__no,
.vxe-body--row.row--hover .sf-seq__no {
  display: none;
}

.vxe-body--row:hover .sf-seq__box,
.vxe-body--row.row--hover .sf-seq__box {
  display: inline-flex;
}
</style>
