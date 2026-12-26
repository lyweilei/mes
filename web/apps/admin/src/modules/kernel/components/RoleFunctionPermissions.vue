<script setup lang="ts">
import type { PermissionItemDto } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { groupPermissions, setCodes, type PermissionObject } from './permission-model'

/** 功能权限树：模块 → 对象 → 动作；对象行可整行全选 */
const props = defineProps<{ items: readonly PermissionItemDto[]; disabled?: boolean }>()
const codes = defineModel<string[]>({ required: true })

const { t, te } = useI18n()
const groups = computed(() => groupPermissions(props.items))

const moduleName = (module: string): string =>
  te(`menu.${module}.root`) ? t(`menu.${module}.root`) : module
const objectName = (o: PermissionObject): string =>
  te(`object.${o.key}`) ? t(`object.${o.key}`) : o.object

function objectCodes(o: PermissionObject): string[] {
  return o.entries.map((e) => e.code)
}
const allChecked = (o: PermissionObject): boolean =>
  objectCodes(o).every((c) => codes.value.includes(c))
const someChecked = (o: PermissionObject): boolean =>
  !allChecked(o) && objectCodes(o).some((c) => codes.value.includes(c))
</script>

<template>
  <div class="role-perms">
    <section v-for="group in groups" :key="group.module" class="role-perms__module">
      <h4
        class="role-perms__module-title tw:m-[var(--el-spacing-md,_12px)_0_var(--el-spacing-sm,_8px)]"
      >
        {{ moduleName(group.module) }}
      </h4>
      <div
        v-for="object in group.objects"
        :key="object.key"
        class="role-perms__row tw:flex tw:flex-wrap tw:items-center tw:p-[4px_0] tw:[border-bottom:1px_solid_var(--el-border-color-lighter)]"
      >
        <el-checkbox
          class="role-perms__object"
          :model-value="allChecked(object)"
          :indeterminate="someChecked(object)"
          :disabled="disabled"
          @change="codes = setCodes(codes, objectCodes(object), $event as boolean)"
        >
          {{ objectName(object) }}
        </el-checkbox>
        <el-checkbox
          v-for="entry in object.entries"
          :key="entry.code"
          :model-value="codes.includes(entry.code)"
          :disabled="disabled"
          @change="codes = setCodes(codes, [entry.code], $event as boolean)"
        >
          {{ t(entry.nameKey) }}
        </el-checkbox>
      </div>
    </section>
  </div>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.role-perms__object {
  @apply tw:w-[180px] tw:font-semibold;
}
</style>
