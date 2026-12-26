<script setup lang="ts">
import { ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { queryUserOptions, type UserOption } from '@/platform/api/users'

/** 角色成员：在启用的用户里多选，整体替换（`setRoleUsers`） */
defineProps<{ disabled?: boolean; saving?: boolean }>()
const userIds = defineModel<string[]>({ required: true })
const emit = defineEmits<{ save: [] }>()

const { t } = useI18n()
const api = useApi()
const users = shallowRef<UserOption[]>([])
const loading = ref(false)

async function load(): Promise<void> {
  loading.value = true
  try {
    users.value = await queryUserOptions(api)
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
@reference '../../../app/styles/index.css';

.role-members {
  @apply tw:flex tw:gap-ui-sm tw:items-start;
}

.role-members__select {
  @apply tw:flex-1;
}
</style>
