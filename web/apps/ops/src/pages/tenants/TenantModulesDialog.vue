<script setup lang="ts">
import { isProblemDetails, type AvailableModuleDto, type TenantDto } from '@mes/api-client'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import { moduleLabel } from './tenant-display'

const props = defineProps<{ tenant: TenantDto | null }>()
const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ saved: [tenant: TenantDto] }>()

const { t, te } = useI18n()
const api = useApi()

const available = ref<AvailableModuleDto[]>([])
const selected = ref<string[]>([])
const loadFailed = ref(false)
const fieldError = ref<string | null>(null)
const notice = ref<string | null>(null)
const submitting = ref(false)

const requiredModules = computed(() => available.value.filter((m) => m.required).map((m) => m.code))

async function loadModules(): Promise<void> {
  loadFailed.value = false
  try {
    available.value = await api.tenants.listAvailableModules()
    onChange(selected.value) // 只补上必选模块，不覆盖加载期间已做的勾选
  } catch {
    loadFailed.value = true
  }
}

// 每次打开都以租户当前开通的模块为起点
watch(visible, (open) => {
  if (open) {
    selected.value = [...(props.tenant?.modules ?? [])]
    fieldError.value = null
    notice.value = null
    void loadModules()
  }
})

function onChange(value: unknown): void {
  // 必选模块不可取消
  const next = new Set(Array.isArray(value) ? (value as string[]) : [])
  for (const code of requiredModules.value) {
    next.add(code)
  }
  selected.value = [...next]
}

async function submit(): Promise<void> {
  if (!props.tenant || submitting.value || loadFailed.value) {
    return
  }
  submitting.value = true
  fieldError.value = null
  notice.value = null
  try {
    const result = await api.tenants.updateTenantModules(props.tenant.id, {
      modules: selected.value,
    })
    visible.value = false
    emit('saved', result)
  } catch (error) {
    const field = isProblemDetails(error)
      ? (error.errors ?? []).find((e) => e.field === 'modules')
      : undefined
    if (field) {
      fieldError.value = t(field.messageKey, field.args ?? {})
    } else {
      notice.value = errorText(error, t)
    }
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-dialog v-model="visible" :title="t('ui.ops.tenant.modules.title')" width="480px">
    <el-alert
      v-if="notice"
      class="tenant-modules__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <p class="tenant-modules__hint">{{ t('ui.ops.tenant.modules.hint') }}</p>
    <el-form label-position="top" @submit.prevent>
      <el-form-item :label="t('ui.ops.tenant.column.modules')" :error="fieldError ?? ''">
        <el-alert
          v-if="loadFailed"
          type="warning"
          :title="t('ui.ops.tenant.create.modules_load_failed')"
          :closable="false"
        >
          <el-button link type="primary" @click="loadModules">
            {{ t('common.action.retry') }}
          </el-button>
        </el-alert>
        <el-checkbox-group v-else :model-value="selected" @change="onChange">
          <el-checkbox
            v-for="m in available"
            :key="m.code"
            :value="m.code"
            :disabled="m.required"
            :label="moduleLabel(m.code, t, te)"
          />
        </el-checkbox-group>
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="visible = false">{{ t('common.action.cancel') }}</el-button>
      <el-button
        class="tenant-modules__submit"
        type="primary"
        :loading="submitting"
        :disabled="loadFailed"
        @click="submit"
      >
        {{ t('common.action.confirm') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.tenant-modules__notice {
  margin-bottom: 16px;
}

.tenant-modules__hint {
  margin: 0 0 12px;
  color: var(--el-text-color-secondary);
}
</style>
