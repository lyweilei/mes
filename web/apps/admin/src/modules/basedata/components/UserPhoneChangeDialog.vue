<script setup lang="ts">
import { isProblemDetails } from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'
/** 与登录、用户表单一致：11 位、以 1 开头 */
const PHONE_PATTERN = /^1\d{10}$/

/**
 * 换绑手机号（F-A06，BE-103，ADR 0045）：输入新手机号 → 获取验证码（发到新号码，限流同登录）→ 输入验证码确认。
 * 换绑后旧号码立即释放、只能用新号码登录；用户 ID 与历史记录不变。
 */
/** 要换绑的用户：由用户记录取出的当前手机号与版本 */
export interface PhoneChangeTarget {
  id: string
  phone: string
  version: number | null
}

const props = defineProps<{
  user: PhoneChangeTarget | null
}>()
const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{ changed: [] }>()

const { t } = useI18n()
const api = useApi()

const newPhone = ref('')
const code = ref('')
const errorList = ref<FieldError[]>([])
const sending = ref(false)
const saving = ref(false)
/** 已请求过验证码（才允许输入验证码并确认） */
const codeSent = ref(false)
/** 距离可以重新获取验证码的秒数 */
const cooldown = ref(0)
/** 换绑用的版本号：并发冲突重新加载后更新 */
const version = ref<number | null>(null)
let timer: ReturnType<typeof setInterval> | undefined

const errors = computed(() => {
  const map = new Map<string, string>()
  for (const item of errorList.value) {
    if (!map.has(item.field)) {
      map.set(item.field, t(item.messageKey, (item.args ?? {}) as Record<string, JsonValue>))
    }
  }
  return map
})
const canSend = computed(() => !sending.value && cooldown.value === 0)
const sendText = computed(() =>
  cooldown.value > 0
    ? t('ui.basedata.user.phone.resend_after', { seconds: cooldown.value })
    : t('ui.basedata.user.phone.send_code'),
)

function fieldError(field: string, key: string): FieldError {
  return { field, code: key, messageKey: key }
}

function stopTimer(): void {
  if (timer !== undefined) {
    clearInterval(timer)
    timer = undefined
  }
}

function startCooldown(seconds: number): void {
  stopTimer()
  cooldown.value = Math.max(0, Math.ceil(seconds))
  if (cooldown.value === 0) {
    return
  }
  timer = setInterval(() => {
    cooldown.value -= 1
    if (cooldown.value <= 0) {
      cooldown.value = 0
      stopTimer()
    }
  }, 1000)
}

/** 新手机号的本地校验；后端同样会判定（占用、与当前相同等只有后端知道） */
function checkPhone(): FieldError | null {
  const phone = newPhone.value.trim()
  if (phone === '') {
    return fieldError('newPhone', 'validation.required')
  }
  if (!PHONE_PATTERN.test(phone)) {
    return fieldError('newPhone', 'validation.pattern')
  }
  if (phone === props.user?.phone) {
    return fieldError('newPhone', 'ui.basedata.user.phone.same_as_current')
  }
  return null
}

function reset(user: PhoneChangeTarget | null): void {
  stopTimer()
  cooldown.value = 0
  newPhone.value = ''
  code.value = ''
  errorList.value = []
  codeSent.value = false
  version.value = user?.version ?? null
}

/** 把后端的字段错误（路径 newPhone / code / version）放到对应输入框下，其余错误弹提示 */
function showError(error: unknown): void {
  if (isProblemDetails(error) && error.errors && error.errors.length > 0) {
    const fields = error.errors as FieldError[]
    errorList.value = fields
    // 版本号等没有输入框的字段错误不能悄悄丢掉：同时弹提示
    if (fields.some((item) => item.field !== 'newPhone' && item.field !== 'code')) {
      notifyError(error, t)
    }
    return
  }
  const known = new Map([
    ['auth.phone.occupied', 'newPhone'],
    ['basedata.user.phone_unchanged', 'newPhone'],
    ['auth.sms.code_invalid', 'code'],
    ['auth.sms.code_expired', 'code'],
    ['auth.sms.attempts_exceeded', 'code'],
  ])
  const field = isProblemDetails(error) ? known.get(error.code) : undefined
  if (field && isProblemDetails(error)) {
    errorList.value = [{ field, code: error.code, messageKey: error.messageKey, args: error.args }]
    return
  }
  notifyError(error, t)
}

async function sendCode(): Promise<void> {
  const invalid = checkPhone()
  errorList.value = invalid ? [invalid] : []
  if (invalid || !props.user) {
    return
  }
  sending.value = true
  try {
    const sent = await api.basedata.sendUserPhoneChangeCode(props.user.id, {
      newPhone: newPhone.value.trim(),
    })
    codeSent.value = true
    startCooldown(sent.resendAfterSeconds)
    ElMessage.success(t('ui.basedata.user.phone.sent'))
  } catch (error) {
    showError(error)
  } finally {
    sending.value = false
  }
}

async function confirm(): Promise<void> {
  const list: FieldError[] = []
  const phoneError = checkPhone()
  if (phoneError) {
    list.push(phoneError)
  }
  if (code.value.trim() === '') {
    list.push(fieldError('code', 'validation.required'))
  }
  errorList.value = list
  if (list.length > 0 || !props.user) {
    return
  }
  saving.value = true
  try {
    await api.basedata.changeUserPhone(props.user.id, {
      newPhone: newPhone.value.trim(),
      code: code.value.trim(),
      version: version.value,
    })
    ElMessage.success(t('ui.basedata.user.phone.changed'))
    open.value = false
    emit('changed')
  } catch (error) {
    await onConfirmFailed(error)
  } finally {
    saving.value = false
  }
}

async function onConfirmFailed(error: unknown): Promise<void> {
  if (isProblemDetails(error) && error.code === CONCURRENCY_CONFLICT && props.user) {
    const reload = await ElMessageBox.confirm(errorText(error, t), {
      type: 'warning',
      confirmButtonText: t('common.action.reload'),
      cancelButtonText: t('common.action.cancel'),
    }).then(
      () => true,
      () => false,
    )
    if (reload) {
      try {
        version.value = (await api.basedata.getUser(props.user.id)).version ?? null
      } catch (reloadError) {
        notifyError(reloadError, t)
      }
    }
    return
  }
  showError(error)
}

watch(open, (value) => {
  if (value) {
    reset(props.user)
  } else {
    stopTimer()
  }
})
onBeforeUnmount(stopTimer)
</script>

<template>
  <el-dialog
    v-model="open"
    :title="t('ui.basedata.user.phone.title')"
    width="480px"
    destroy-on-close
  >
    <el-form label-width="100px" @submit.prevent>
      <el-form-item :label="t('ui.basedata.user.phone.current')">
        <span class="phone-change__current">{{ user?.phone }}</span>
      </el-form-item>
      <el-form-item
        :label="t('ui.basedata.user.phone.new')"
        :error="errors.get('newPhone')"
        required
      >
        <el-input v-model="newPhone" maxlength="11" :disabled="saving" />
      </el-form-item>
      <el-form-item :label="t('ui.basedata.user.phone.code')" :error="errors.get('code')" required>
        <div class="phone-change__code">
          <el-input v-model="code" maxlength="6" :disabled="!codeSent || saving" />
          <el-button :disabled="!canSend" :loading="sending" @click="sendCode">
            {{ sendText }}
          </el-button>
        </div>
      </el-form-item>
      <div class="phone-change__hint">{{ t('ui.basedata.user.phone.hint') }}</div>
    </el-form>
    <template #footer>
      <el-button @click="open = false">{{ t('common.action.cancel') }}</el-button>
      <el-button type="primary" :loading="saving" :disabled="!codeSent" @click="confirm">
        {{ t('ui.basedata.user.phone.confirm') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.phone-change__code {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  width: 100%;
}

.phone-change__hint {
  padding-left: 100px;
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}
</style>
