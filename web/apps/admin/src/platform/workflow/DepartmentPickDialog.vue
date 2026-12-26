<script setup lang="ts">
// 多部门用户提交审批时选择发起部门（FE-206）；配合 useSubmitWithDepartment。
import type { MyDepartmentDto } from '@mes/api-client'
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

const props = defineProps<{ open: boolean; options: readonly MyDepartmentDto[] }>()
const emit = defineEmits<{ choose: [id: string | null] }>()

const { t } = useI18n()
const selected = ref<string | null>(null)
const touched = ref(false)

watch(
  () => props.open,
  () => {
    selected.value = null
    touched.value = false
  },
)

function confirm(): void {
  touched.value = true
  if (selected.value !== null) {
    emit('choose', selected.value)
  }
}
</script>

<template>
  <el-dialog
    :model-value="open"
    :title="t('ui.kernel.approval.department_pick.title')"
    width="420px"
    @close="emit('choose', null)"
  >
    <p>{{ t('ui.kernel.approval.department_pick.hint') }}</p>
    <el-form label-position="top" @submit.prevent>
      <el-form-item
        :label="t('ui.kernel.approval.department_pick.label')"
        :error="
          touched && selected === null ? t('ui.kernel.approval.department_pick.required') : ''
        "
      >
        <el-select v-model="selected" class="department-pick__select">
          <el-option v-for="d in options" :key="d.id" :label="d.name" :value="d.id" />
        </el-select>
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="emit('choose', null)">{{ t('common.action.cancel') }}</el-button>
      <el-button type="primary" @click="confirm">{{ t('common.action.confirm') }}</el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.department-pick__select {
  @apply tw:w-full;
}
</style>
