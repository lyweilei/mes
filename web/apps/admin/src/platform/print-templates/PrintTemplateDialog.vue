<script setup lang="ts">
// 「编辑打印模板」对话框（FE-323，F-K08）：顶栏「打印模板」按钮打开，按当前页面的业务对象加载。
// 只有「在线打印」：说明、可复制的系统模板链接、新建模板（已创建数量 / 50，含系统模板）、模板列表；
// 系统模板只能复制；「编辑」「新建模板」进入全屏设计器，「完成」关闭对话框。
import { Document } from '@element-plus/icons-vue'
import type { PrintTemplateSummaryDto } from '@mes/api-client'
import { toRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import PrintTemplateEditor from './PrintTemplateEditor.vue'
import { ref } from 'vue'
import { MAX_TEMPLATES, usePrintTemplateList } from './usePrintTemplateList'

const props = defineProps<{ objectCode: string }>()
const open = defineModel<boolean>('open', { required: true })

const { t, te } = useI18n()
const list = usePrintTemplateList(toRef(props, 'objectCode'))
/** 正在设计的模板：`undefined` 没有打开设计器，`null` 新建，否则是模板 ID */
const editing = ref<string | null | undefined>(undefined)

const objectName = (): string =>
  te(`ui.${props.objectCode}.title`) ? t(`ui.${props.objectCode}.title`) : props.objectCode

watch(
  open,
  (value) => {
    if (value) {
      void list.load()
    } else {
      editing.value = undefined
    }
  },
  { immediate: true },
)

function closeEditor(): void {
  editing.value = undefined
  void list.load()
}
</script>

<template>
  <el-dialog
    v-model="open"
    :title="t('ui.kernel.print_templates.title')"
    width="760px"
    top="6vh"
    destroy-on-close
    data-test="template-dialog"
  >
    <el-tabs model-value="online">
      <el-tab-pane :label="t('ui.kernel.print_templates.online')" name="online" />
    </el-tabs>
    <p class="tw:text-ui-sm tw:text-muted tw:mb-ui-sm">
      {{ t('ui.kernel.print_templates.intro', { object: objectName() }) }}
    </p>
    <div v-if="list.systemTemplates.value.length > 0" class="tw:mb-ui-sm tw:text-ui-sm">
      <span class="tw:text-muted">{{ t('ui.kernel.print_templates.system_links') }}</span>
      <el-link
        v-for="item in list.systemTemplates.value"
        :key="item.id"
        type="primary"
        underline="never"
        class="tw:ml-ui-sm"
        :disabled="list.atLimit.value || list.busy.value"
        :data-test="`copy-link-${item.id}`"
        @click="list.copy(item.id)"
      >
        {{ item.name }}
      </el-link>
    </div>

    <div class="tw:flex tw:items-center tw:gap-ui-sm tw:mb-ui-sm">
      <el-button
        type="primary"
        :disabled="list.atLimit.value"
        data-test="new-template"
        @click="editing = null"
      >
        {{ t('ui.kernel.print_templates.create') }}
      </el-button>
      <span class="tw:text-ui-sm tw:text-muted" data-test="template-count">
        {{
          t('ui.kernel.print_templates.count', {
            count: list.templates.value.length,
            max: MAX_TEMPLATES,
          })
        }}
      </span>
    </div>

    <el-result
      v-if="list.failed.value"
      icon="error"
      :title="t('ui.kernel.print_design.load_failed')"
    >
      <template #extra>
        <el-button type="primary" @click="list.load()">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <el-table
      v-else
      v-loading="list.loading.value"
      :data="list.templates.value"
      row-key="id"
      size="small"
    >
      <el-table-column type="index" :label="t('ui.kernel.print_templates.no')" width="64" />
      <el-table-column :label="t('ui.kernel.print_design.name')" min-width="220">
        <template #default="{ row }">
          <el-icon class="tw:mr-ui-xs"><Document /></el-icon>
          <span :data-test="`name-${row.id}`">{{ row.name }}</span>
          <el-tag v-if="row.isSystem" size="small" class="tw:ml-ui-sm" type="info">
            {{ t('ui.kernel.print_templates.system') }}
          </el-tag>
          <el-tag v-if="row.isDefault" size="small" class="tw:ml-ui-sm" type="success">
            {{ t('ui.kernel.print_design.default') }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column :label="t('ui.kernel.print_templates.actions')" width="320">
        <template #default="{ row }">
          <el-button
            link
            type="primary"
            :disabled="row.isSystem"
            :data-test="`edit-${row.id}`"
            @click="editing = row.id"
          >
            {{ t('common.action.edit') }}
          </el-button>
          <el-button
            link
            type="primary"
            :disabled="list.atLimit.value || list.busy.value"
            :data-test="`copy-${row.id}`"
            @click="list.copy(row.id)"
          >
            {{ t('ui.kernel.print_templates.copy') }}
          </el-button>
          <el-button
            link
            type="danger"
            :disabled="row.isSystem || list.busy.value"
            :data-test="`delete-${row.id}`"
            @click="list.remove(row as PrintTemplateSummaryDto)"
          >
            {{ t('common.action.delete') }}
          </el-button>
          <el-button
            link
            type="primary"
            :disabled="row.isDefault || list.busy.value"
            :data-test="`default-${row.id}`"
            @click="list.setDefault(row.id)"
          >
            {{ t('ui.kernel.print_templates.set_default') }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>

    <template #footer>
      <el-button type="primary" data-test="done" @click="open = false">
        {{ t('ui.kernel.print_templates.done') }}
      </el-button>
    </template>

    <PrintTemplateEditor
      v-if="editing !== undefined"
      :object-code="objectCode"
      :template-id="editing"
      @close="closeEditor"
    />
  </el-dialog>
</template>
