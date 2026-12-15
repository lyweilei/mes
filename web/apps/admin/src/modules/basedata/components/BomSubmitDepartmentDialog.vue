<script setup lang="ts">
import type { DepartmentDto } from '@mes/api-client'
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

/**
 * 发起人属于多个部门、审批流又要按部门找审批人时，提交审核需选择发起部门（kernel.approval.department_required）。
 * 候选是全部启用的部门，是否属于发起人由后端校验。
 */
const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{ confirm: [departmentId: string] }>()

const { t } = useI18n()
const api = useApi()
const departments = ref<DepartmentDto[]>([])
const selected = ref<string | null>(null)
const loading = ref(false)

async function load(): Promise<void> {
  selected.value = null
  loading.value = true
  try {
    departments.value = (await api.basedata.listDepartments()).items.filter(
      (item) => item.isEnabled,
    )
  } catch (error) {
    notifyError(error, t)
    open.value = false
  } finally {
    loading.value = false
  }
}

function confirm(): void {
  if (selected.value !== null) {
    open.value = false
    emit('confirm', selected.value)
  }
}

watch(
  open,
  (value) => {
    if (value) {
      void load()
    }
  },
  { immediate: true },
)
</script>

<template>
  <el-dialog
    v-model="open"
    :title="t('ui.basedata.bom.department.title')"
    width="420px"
    destroy-on-close
  >
    <p>{{ t('error.kernel.approval.department_required') }}</p>
    <el-select
      v-model="selected"
      v-loading="loading"
      class="bom-department__select"
      filterable
      :placeholder="t('ui.basedata.bom.department.placeholder')"
    >
      <el-option v-for="item in departments" :key="item.id" :label="item.name" :value="item.id" />
    </el-select>
    <template #footer>
      <el-button @click="open = false">{{ t('common.action.cancel') }}</el-button>
      <el-button type="primary" :disabled="selected === null" @click="confirm">
        {{ t('action.basedata.bom.submit') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.bom-department__select {
  width: 100%;
}
</style>
