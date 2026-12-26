<script setup lang="ts">
import { isProblemDetails, type TenantListItemDto } from '@mes/api-client'
import { reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

/** 导出：把某个租户当前配置导出为配置包的新版本（代码已存在则追加版本）；也可上传此前下载的包文件 */
const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ done: [id: string, current: boolean] }>()

const { t } = useI18n()
const api = useApi()

const mode = ref<'export' | 'upload'>('export')
const form = reactive({ tenantId: '', code: '', name: '', description: '', note: '' })
const uploaded = ref<Record<string, unknown> | null>(null)
const fileName = ref('')
const tenants = ref<TenantListItemDto[]>([])
const tenantLoading = ref(false)
const fieldErrors = ref<Record<string, string>>({})
const notice = ref<string | null>(null)
const submitting = ref(false)

/** 对话框会话序号：关闭 / 重开后，较早发出的请求结果不得改动新会话 */
let generation = 0
/** 文件读取序号：连续选择文件或对话框会话变化后，较早发出的读取结果作废 */
let fileRead = 0

watch(visible, (open) => {
  generation++
  fileRead++
  if (open) {
    mode.value = 'export'
    Object.assign(form, { tenantId: '', code: '', name: '', description: '', note: '' })
    uploaded.value = null
    fileName.value = ''
    fieldErrors.value = {}
    notice.value = null
    void searchTenants('')
  }
})

async function searchTenants(keyword: string): Promise<void> {
  tenantLoading.value = true
  try {
    const result = await api.tenants.listTenants(keyword.trim() || undefined, undefined, 1, 20)
    tenants.value = result.items
  } catch (error) {
    notice.value = errorText(error, t)
  } finally {
    tenantLoading.value = false
  }
}

async function onFile(event: Event): Promise<void> {
  const read = ++fileRead
  const file = (event.target as HTMLInputElement).files?.[0]
  uploaded.value = null
  fileName.value = ''
  delete fieldErrors.value.content
  if (!file) {
    return
  }
  fileName.value = file.name
  try {
    const parsed: unknown = JSON.parse(await file.text())
    if (read !== fileRead) {
      return
    }
    if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) {
      throw new Error('not an object')
    }
    uploaded.value = parsed as Record<string, unknown>
  } catch {
    if (read === fileRead) {
      fieldErrors.value.content = t('ui.ops.config_package.upload.invalid_file')
    }
  }
}

function validate(): boolean {
  const errors: Record<string, string> = {}
  if (!form.code.trim()) {
    errors.code = t('ui.ops.config_package.export.code_required')
  }
  if (!form.name.trim()) {
    errors.name = t('ui.ops.config_package.export.name_required')
  }
  if (mode.value === 'export' && !form.tenantId) {
    errors.tenantId = t('ui.ops.config_package.export.tenant_required')
  }
  if (mode.value === 'upload' && !uploaded.value) {
    errors.content = t('ui.ops.config_package.upload.file_required')
  }
  fieldErrors.value = errors
  return Object.keys(errors).length === 0
}

async function submit(): Promise<void> {
  if (submitting.value || !validate()) {
    return
  }
  submitting.value = true
  notice.value = null
  const common = {
    code: form.code.trim(),
    name: form.name.trim(),
    description: form.description.trim() || null,
    note: form.note.trim() || null,
  }
  const session = generation
  try {
    const result =
      mode.value === 'export'
        ? await api.tenants.exportConfigPackage({ ...common, tenantId: form.tenantId })
        : await api.tenants.uploadConfigPackage({
            ...common,
            content: uploaded.value as never,
          })
    // 请求期间对话框已关闭 / 重开：导出已完成，只通知列表刷新，不关闭新会话
    const current = session === generation
    if (current) {
      visible.value = false
    }
    emit('done', result.id, current)
  } catch (error) {
    if (session !== generation) {
      return
    }
    const fields = isProblemDetails(error) ? (error.errors ?? []) : []
    if (fields.length > 0 && isProblemDetails(error)) {
      const next: Record<string, string> = {}
      for (const f of fields) {
        next[f.field] = t(f.messageKey, f.args ?? {})
      }
      fieldErrors.value = next
    } else {
      notice.value = errorText(error, t)
    }
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-dialog v-model="visible" :title="t('ui.ops.config_package.export.title')" width="520px">
    <el-alert
      v-if="notice"
      class="config-export__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <el-radio-group v-model="mode" class="config-export__mode">
      <el-radio-button value="export">{{
        t('ui.ops.config_package.export.from_tenant')
      }}</el-radio-button>
      <el-radio-button value="upload">{{
        t('ui.ops.config_package.export.from_file')
      }}</el-radio-button>
    </el-radio-group>
    <el-form label-position="top" @submit.prevent>
      <el-form-item
        v-if="mode === 'export'"
        :label="t('ui.ops.config_package.field.source_tenant')"
        :error="fieldErrors.tenantId ?? ''"
        required
      >
        <el-select
          v-model="form.tenantId"
          class="config-export__tenant"
          filterable
          remote
          :remote-method="searchTenants"
          :loading="tenantLoading"
          :placeholder="t('common.placeholder.select')"
        >
          <el-option v-for="item in tenants" :key="item.id" :label="item.name" :value="item.id" />
        </el-select>
      </el-form-item>
      <el-form-item
        v-else
        :label="t('ui.ops.config_package.field.file')"
        :error="fieldErrors.content ?? ''"
        required
      >
        <input
          class="config-export__file"
          type="file"
          accept=".json,application/json"
          @change="onFile"
        />
        <span v-if="fileName">{{ fileName }}</span>
      </el-form-item>
      <el-form-item
        :label="t('ui.ops.config_package.field.code')"
        :error="fieldErrors.code ?? ''"
        required
      >
        <el-input v-model="form.code" class="config-export__code" maxlength="64" />
      </el-form-item>
      <el-form-item
        :label="t('ui.ops.config_package.field.name')"
        :error="fieldErrors.name ?? ''"
        required
      >
        <el-input v-model="form.name" class="config-export__name" maxlength="100" />
      </el-form-item>
      <el-form-item :label="t('ui.ops.config_package.field.description')">
        <el-input v-model="form.description" type="textarea" :rows="2" maxlength="500" />
      </el-form-item>
      <el-form-item :label="t('ui.ops.config_package.field.note')">
        <el-input v-model="form.note" maxlength="200" />
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="visible = false">{{ t('common.action.cancel') }}</el-button>
      <el-button class="config-export__submit" type="primary" :loading="submitting" @click="submit">
        {{ t('common.action.confirm') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.config-export__notice,
.config-export__mode {
  @apply tw:mb-[16px];
}

.config-export__tenant {
  @apply tw:w-full;
}
</style>
