<script setup lang="ts">
// 打印对话框（FE-302，F-K08）：选模板 → PDF 预览 → 打印 / 下载；记录超过同步上限时改提交后台任务。
import { computed, ref, toRef, useTemplateRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { PRINT_ASYNC_MAX, PRINT_SYNC_MAX, usePrint } from './usePrint'

const props = defineProps<{ objectCode: string; ids: string[] }>()
const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{ queued: [] }>()

const { t } = useI18n()
const print = usePrint(toRef(props, 'objectCode'), toRef(props, 'ids'))
const frame = useTemplateRef<HTMLIFrameElement>('frame')
const templateModel = ref<string | null>(null)

const count = computed(() => props.ids.length)
const hasTemplates = computed(() => print.templates.value.length > 0)

watch(
  open,
  (value) => {
    if (value) {
      void print.load()
    } else {
      print.reset()
    }
  },
  { immediate: true },
)
watch(print.templateId, (id) => (templateModel.value = id), { immediate: true })

function onTemplateChange(id: string): void {
  void print.selectTemplate(id)
}

/** 交给浏览器的打印对话框：打印预览 iframe 里的 PDF */
function printFrame(): void {
  const target = frame.value?.contentWindow
  if (target) {
    target.focus()
    target.print()
  }
}

async function enqueue(): Promise<void> {
  if (await print.enqueue()) {
    open.value = false
    emit('queued')
  }
}
</script>

<template>
  <el-dialog
    v-model="open"
    :title="t('ui.kernel.print.dialog_title', { count })"
    width="880px"
    top="5vh"
    destroy-on-close
  >
    <el-result v-if="print.failed.value" icon="error" :title="t('ui.kernel.print.load_failed')">
      <template #extra>
        <el-button type="primary" @click="print.load()">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <el-empty
      v-else-if="!print.loading.value && !hasTemplates"
      :description="t('ui.kernel.print.no_template')"
      data-test="no-template"
    />
    <div v-else v-loading="print.loading.value">
      <div class="print-dialog__bar">
        <span>{{ t('ui.kernel.print.template') }}</span>
        <el-select
          v-model="templateModel"
          class="print-dialog__template"
          data-test="template"
          @change="onTemplateChange"
        >
          <el-option
            v-for="item in print.templates.value"
            :key="item.id"
            :value="item.id"
            :label="
              item.isDefault ? `${item.name}（${t('ui.kernel.print_design.default')}）` : item.name
            "
          />
        </el-select>
      </div>
      <el-alert
        v-if="print.overLimit.value"
        type="error"
        :closable="false"
        :title="t('ui.kernel.print.over_limit', { max: PRINT_ASYNC_MAX })"
        data-test="over-limit"
      />
      <el-alert
        v-else-if="print.tooMany.value"
        type="info"
        :closable="false"
        :title="t('ui.kernel.print.too_many', { max: PRINT_SYNC_MAX })"
        data-test="too-many"
      />
      <div v-else v-loading="print.rendering.value" class="print-dialog__preview">
        <iframe
          v-if="print.pdfUrl.value"
          ref="frame"
          :src="print.pdfUrl.value"
          :title="t('ui.kernel.print.preview_title')"
          class="print-dialog__frame"
        />
      </div>
    </div>
    <template #footer>
      <el-button @click="open = false">{{ t('common.action.close') }}</el-button>
      <el-button
        v-if="print.tooMany.value"
        type="primary"
        :loading="print.submitting.value"
        :disabled="print.overLimit.value || !hasTemplates || print.templateId.value === null"
        data-test="enqueue"
        @click="enqueue"
      >
        {{ t('ui.kernel.print.background') }}
      </el-button>
      <template v-else>
        <el-button :disabled="!print.pdfUrl.value" data-test="download" @click="print.download()">
          {{ t('ui.kernel.print.download') }}
        </el-button>
        <el-button
          type="primary"
          :disabled="!print.pdfUrl.value"
          data-test="print"
          @click="printFrame"
        >
          {{ t('ui.kernel.print.print') }}
        </el-button>
      </template>
    </template>
  </el-dialog>
</template>

<style scoped>
.print-dialog__bar {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 12px;
}

.print-dialog__template {
  width: 280px;
}

.print-dialog__preview {
  height: 62vh;
  border: 1px solid var(--el-border-color);
}

.print-dialog__frame {
  width: 100%;
  height: 100%;
  border: 0;
}
</style>
