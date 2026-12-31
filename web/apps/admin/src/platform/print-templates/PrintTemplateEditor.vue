<script setup lang="ts">
// 全屏设计器（FE-323）：面包屑「业务对象名 > 编辑打印模板」，模板名称直接编辑（最长 50 字），
// 导入 / 导出（JSON，只含模板设计）、预览（后端渲染，示例数据）、保存（保存后留在设计器）；有未保存改动离开时提示。
import type { PrintLayoutV2 } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { MAX_TEMPLATE_NAME_LENGTH } from '@/platform/print-designer/layout-ops'
import PrintDesigner from '@/platform/print-designer/PrintDesigner.vue'
import PrintPreviewDialog from '@/platform/print-designer/PrintPreviewDialog.vue'

import { usePrintTemplates } from './usePrintTemplates'

const props = defineProps<{ objectCode: string; templateId: string | null }>()
const emit = defineEmits<{ close: [] }>()

const { t, te } = useI18n()
const api = useApi()
const state = usePrintTemplates({ objectCode: props.objectCode })
const { draft, fields, layoutErrors, nameError, previewUrl, previewPages } = state
const picker = ref<HTMLInputElement | null>(null)

const objectName = te(`ui.${props.objectCode}.title`)
  ? t(`ui.${props.objectCode}.title`)
  : props.objectCode

onMounted(() => void state.open(props.templateId))

/** 有未保存的改动时先确认；返回是否可以离开 */
async function confirmLeave(): Promise<boolean> {
  if (!state.dirty.value) {
    return true
  }
  return ElMessageBox.confirm(t('ui.kernel.print_templates.leave_confirm'), {
    type: 'warning',
    confirmButtonText: t('ui.kernel.print_templates.leave'),
    cancelButtonText: t('common.action.cancel'),
  }).then(
    () => true,
    () => false,
  )
}

async function close(): Promise<void> {
  if (await confirmLeave()) {
    emit('close')
  }
}

async function exportFile(): Promise<void> {
  const id = state.selectedId.value
  if (id === null) {
    return
  }
  try {
    const file = await api.kernel.exportPrintTemplate(id)
    const blob = new Blob([JSON.stringify(file, null, 2)], { type: 'application/json' })
    const link = document.createElement('a')
    link.href = URL.createObjectURL(blob)
    link.download = `${draft.value.name || 'template'}.json`
    link.click()
    URL.revokeObjectURL(link.href)
  } catch (error) {
    notifyError(error, t)
  }
}

/** 导入：只取文件里的版面放进当前草稿（不立即保存）；对象不一致或不是 v2 版面都拒绝 */
async function importFile(event: Event): Promise<void> {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) {
    return
  }
  try {
    const parsed = JSON.parse(await file.text()) as {
      objectCode?: string
      name?: string
      layout?: PrintLayoutV2
    }
    if (parsed.objectCode !== props.objectCode || parsed.layout?.version !== 2) {
      throw new Error('invalid')
    }
    draft.value.layout = parsed.layout
    if (!draft.value.name && parsed.name) {
      draft.value.name = parsed.name.slice(0, MAX_TEMPLATE_NAME_LENGTH)
    }
  } catch {
    ElMessage.error(t('ui.kernel.print_templates.import_invalid'))
  }
}
</script>

<template>
  <el-dialog
    :model-value="true"
    fullscreen
    :show-close="false"
    append-to-body
    class="pte"
    data-test="template-editor"
    @close="close"
  >
    <template #header>
      <div class="tw:flex tw:items-center tw:gap-ui-md tw:flex-wrap">
        <el-breadcrumb separator=">">
          <el-breadcrumb-item>
            <el-link underline="never" data-test="back" @click="close">{{ objectName }}</el-link>
          </el-breadcrumb-item>
          <el-breadcrumb-item>{{ t('ui.kernel.print_templates.edit_title') }}</el-breadcrumb-item>
        </el-breadcrumb>
        <el-form-item :error="nameError" class="tw:mb-0!">
          <el-input
            v-model="draft.name"
            :maxlength="MAX_TEMPLATE_NAME_LENGTH"
            :placeholder="t('ui.kernel.print_design.name')"
            :disabled="draft.system"
            class="tw:w-[260px]"
            data-test="name"
          />
        </el-form-item>
        <span class="tw:flex-1" />
        <input
          ref="picker"
          type="file"
          accept=".json,application/json"
          hidden
          @change="importFile"
        />
        <el-button :disabled="draft.system" data-test="import" @click="picker?.click()">
          {{ t('ui.kernel.print_templates.import') }}
        </el-button>
        <el-button
          :disabled="state.selectedId.value === null"
          data-test="export"
          @click="exportFile"
        >
          {{ t('ui.kernel.print_templates.export') }}
        </el-button>
        <el-button :loading="state.previewing.value" data-test="preview" @click="state.preview()">
          {{ t('ui.kernel.print_templates.preview') }}
        </el-button>
        <el-button
          type="primary"
          :loading="state.saving.value"
          :disabled="draft.system"
          data-test="save"
          @click="state.save()"
        >
          {{ t('common.action.save') }}
        </el-button>
        <el-button data-test="close" @click="close">{{ t('common.action.close') }}</el-button>
      </div>
    </template>

    <el-alert
      v-if="draft.legacy"
      type="warning"
      :closable="false"
      show-icon
      :title="t('ui.kernel.print_designer.legacy')"
      class="tw:mb-ui-sm"
    />
    <el-alert
      v-if="draft.system"
      type="info"
      :closable="false"
      show-icon
      :title="t('ui.kernel.print_designer.system_readonly')"
      class="tw:mb-ui-sm"
    />
    <el-result
      v-if="state.failed.value"
      icon="error"
      :title="t('ui.kernel.print_design.load_failed')"
    >
      <template #extra>
        <el-button type="primary" @click="state.open(templateId)">{{
          t('common.action.retry')
        }}</el-button>
      </template>
    </el-result>
    <PrintDesigner
      v-else
      v-model="draft.layout"
      v-loading="state.loading.value"
      :fields="fields"
      :errors="layoutErrors"
    />
    <PrintPreviewDialog :url="previewUrl" :pages="previewPages" @close="state.closePreview()" />
  </el-dialog>
</template>
