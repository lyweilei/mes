<script setup lang="ts">
// 办理动作的附言框：同意 / 驳回填附言（驳回必填），转交另需选择目标用户。
import type { LookupItem } from '@mes/api-client'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

export type ApprovalActionKind = 'approve' | 'reject' | 'transfer'

const props = defineProps<{
  action: ApprovalActionKind | null
  /** 转交候选：来自「只要登录」的用户候选接口（启用用户，label 为姓名，attrs.account 为账号） */
  users: readonly LookupItem[]
  currentUserId: string | null
  submitting: boolean
  searchUsers: (keyword: string) => void
}>()
const emit = defineEmits<{
  confirm: [payload: { action: ApprovalActionKind; comment: string; toUserId: string | null }]
  cancel: []
}>()

const { t } = useI18n()
const comment = ref('')
const toUserId = ref<string | null>(null)
const touched = ref(false)

watch(
  () => props.action,
  () => {
    comment.value = ''
    toUserId.value = null
    touched.value = false
  },
)

const visible = computed(() => props.action !== null)
const candidates = computed(() =>
  props.users
    .filter((u) => u.id !== props.currentUserId)
    .map((u) => {
      const account = u.attrs?.account
      return { id: u.id, label: typeof account === 'string' ? `${u.label}（${account}）` : u.label }
    }),
)
const commentMissing = computed(
  () => props.action === 'reject' && comment.value.trim().length === 0,
)
const targetMissing = computed(() => props.action === 'transfer' && toUserId.value === null)

function confirm(): void {
  touched.value = true
  if (!props.action || commentMissing.value || targetMissing.value) {
    return
  }
  emit('confirm', {
    action: props.action,
    comment: comment.value.trim(),
    toUserId: toUserId.value,
  })
}
</script>

<template>
  <el-dialog
    :model-value="visible"
    :title="action ? t(`ui.kernel.approval.center.action.${action}`) : ''"
    width="480px"
    @close="emit('cancel')"
  >
    <el-form label-position="top" @submit.prevent>
      <el-form-item
        v-if="action === 'transfer'"
        :label="t('ui.kernel.approval.center.transfer_to')"
        :error="touched && targetMissing ? t('ui.kernel.approval.center.transfer_required') : ''"
      >
        <el-select
          v-model="toUserId"
          filterable
          remote
          :remote-method="searchUsers"
          class="approval-action__select"
        >
          <el-option v-for="u in candidates" :key="u.id" :label="u.label" :value="u.id" />
        </el-select>
      </el-form-item>
      <el-form-item
        :label="t('ui.kernel.approval.center.comment')"
        :error="touched && commentMissing ? t('ui.kernel.approval.center.comment_required') : ''"
      >
        <el-input v-model="comment" type="textarea" :rows="3" maxlength="500" show-word-limit />
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="emit('cancel')">{{ t('common.action.cancel') }}</el-button>
      <el-button type="primary" :loading="submitting" @click="confirm">
        {{ t('common.action.confirm') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.approval-action__select {
  @apply tw:w-full;
}
</style>
