<script setup lang="ts">
import type { UserDto } from '@mes/api-client'
import { ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

const PAGE_SIZE = 200
/** 最多读取的用户页数（共 1000 人）；超出的成员仍保留，只是显示为 ID */
const MAX_PAGES = 5

/** 角色成员：在启用的用户里多选，整体替换（`setRoleUsers`） */
defineProps<{ disabled?: boolean; saving?: boolean }>()
const userIds = defineModel<string[]>({ required: true })
const emit = defineEmits<{ save: [] }>()

const { t } = useI18n()
const api = useApi()
const users = shallowRef<UserDto[]>([])
const loading = ref(false)

async function load(): Promise<void> {
  loading.value = true
  try {
    const all: UserDto[] = []
    for (let page = 1; page <= MAX_PAGES; page++) {
      const result = await api.basedata.listUsers(undefined, undefined, undefined, page, PAGE_SIZE)
      all.push(...result.items)
      if (all.length >= result.total) {
        break
      }
    }
    users.value = all
  } catch (error) {
    notifyError(error, t)
  } finally {
    loading.value = false
  }
}

void load()
</script>

<template>
  <div class="role-members">
    <el-select
      v-model="userIds"
      class="role-members__select"
      multiple
      filterable
      collapse-tags-tooltip
      :loading="loading"
      :disabled="disabled"
      :placeholder="t('common.placeholder.select')"
    >
      <el-option
        v-for="user in users"
        :key="user.id"
        :value="user.id"
        :label="`${user.name}（${user.account}）`"
        :disabled="!user.isEnabled && !userIds.includes(user.id)"
      />
    </el-select>
    <el-button
      v-permission="'kernel.role.manage'"
      type="primary"
      :disabled="disabled"
      :loading="saving"
      @click="emit('save')"
    >
      {{ t('ui.kernel.role.save_members') }}
    </el-button>
  </div>
</template>

<style scoped>
.role-members {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  align-items: flex-start;
}

.role-members__select {
  flex: 1;
}
</style>
