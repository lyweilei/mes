<script setup lang="ts">
import { useI18n } from 'vue-i18n'

import { DATA_SCOPES, withEntry } from './permission-model'

/** 数据范围：角色默认范围 + 逐个对象覆盖（空 = 跟随默认）；多角色、多部门取并集由后端计算 */
defineProps<{ objectCodes: readonly string[]; disabled?: boolean }>()
const defaultScope = defineModel<string>('defaultScope', { required: true })
const overrides = defineModel<Record<string, string>>('overrides', { required: true })

const { t, te } = useI18n()
const label = (code: string): string => (te(`object.${code}`) ? t(`object.${code}`) : code)
</script>

<template>
  <el-form label-width="180px" @submit.prevent>
    <el-form-item :label="t('ui.kernel.role.default_scope')">
      <el-select v-model="defaultScope" :disabled="disabled">
        <el-option
          v-for="scope in DATA_SCOPES"
          :key="scope"
          :value="scope"
          :label="t(`enum.kernel.data_scope.${scope}`)"
        />
      </el-select>
    </el-form-item>
    <el-form-item v-for="code in objectCodes" :key="code" :label="label(code)">
      <el-select
        :model-value="overrides[code] ?? ''"
        :disabled="disabled"
        @update:model-value="overrides = withEntry(overrides, code, $event)"
      >
        <el-option value="" :label="t('ui.kernel.role.scope_follow_default')" />
        <el-option
          v-for="scope in DATA_SCOPES"
          :key="scope"
          :value="scope"
          :label="t(`enum.kernel.data_scope.${scope}`)"
        />
      </el-select>
    </el-form-item>
    <div class="role-scopes__hint">{{ t('ui.kernel.role.scope_hint') }}</div>
  </el-form>
</template>

<style scoped>
.role-scopes__hint {
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}
</style>
