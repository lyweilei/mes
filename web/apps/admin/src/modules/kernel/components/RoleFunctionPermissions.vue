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
      <h4 class="role-perms__module-title">{{ moduleName(group.module) }}</h4>
      <div v-for="object in group.objects" :key="object.key" class="role-perms__row">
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
.role-perms__module-title {
  margin: var(--el-spacing-md, 12px) 0 var(--el-spacing-sm, 8px);
}

.role-perms__row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  padding: 4px 0;
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.role-perms__object {
  width: 180px;
  font-weight: 600;
}
</style>
