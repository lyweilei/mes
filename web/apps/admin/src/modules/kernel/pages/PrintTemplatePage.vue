<script setup lang="ts">
// 打印模板设置（FE-301，F-K08）：选可打印对象 → 该对象的多套模板 → 拖拽设计版面（纸张 / 页眉页脚 /
// 文本 / 字段 / 明细表 / 条码二维码 / 图片），保存前可用示例数据预览 PDF。
// 一个对象可有多套模板、至多一套默认（ADR 0069 #3、#10）；打印时选模板在 FE-302。
import { useI18n } from 'vue-i18n'

import PrintDesigner from '@/platform/print-designer/PrintDesigner.vue'
import { MAX_TEMPLATE_NAME_LENGTH } from '@/platform/print-designer/layout-model'

import { usePrintTemplates } from '../components/usePrintTemplates'

const { t } = useI18n()
const {
  objects,
  objectCode,
  fields,
  templates,
  selectedId,
  draft,
  loading,
  failed,
  saving,
  previewing,
  previewUrl,
  layoutErrors,
  nameError,
  objectLabel,
  load,
  loadObject,
  select,
  startCreate,
  save,
  remove,
  preview,
  closePreview,
} = usePrintTemplates()

void load()
</script>

<template>
  <el-card :header="t('ui.kernel.print_design.title')">
    <div class="print-page__toolbar">
      <span>{{ t('ui.kernel.field_manage.object') }}</span>
      <el-select v-model="objectCode" class="print-page__object" @change="loadObject()">
        <el-option
          v-for="item in objects"
          :key="item.code"
          :value="item.code"
          :label="objectLabel(item.code)"
        />
      </el-select>
    </div>
    <el-result v-if="failed" icon="error" :title="t('ui.kernel.print_design.load_failed')">
      <template #extra>
        <el-button type="primary" @click="load()">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <el-empty
      v-else-if="!loading && objects.length === 0"
      :description="t('ui.kernel.print_design.no_objects')"
    />
    <div v-else v-loading="loading" class="print-page">
      <div class="print-page__side">
        <el-button
          v-permission="'kernel.print_template.manage'"
          type="primary"
          @click="startCreate"
        >
          {{ t('ui.kernel.print_design.create') }}
        </el-button>
        <el-menu class="print-page__list" :default-active="selectedId ?? ''">
          <el-menu-item
            v-for="template in templates"
            :key="template.id"
            :index="template.id"
            @click="select(template.id)"
          >
            <span>{{ template.name }}</span>
            <el-tag v-if="template.isDefault" size="small" type="success" class="print-page__tag">
              {{ t('ui.kernel.print_design.default') }}
            </el-tag>
          </el-menu-item>
        </el-menu>
        <div v-if="templates.length === 0" class="print-page__hint">
          {{ t('ui.kernel.print_design.empty_hint') }}
        </div>
      </div>
      <div class="print-page__main">
        <el-form inline class="print-page__head" @submit.prevent>
          <el-form-item :label="t('ui.kernel.print_design.name')" :error="nameError" required>
            <el-input v-model="draft.name" :maxlength="MAX_TEMPLATE_NAME_LENGTH" data-test="name" />
          </el-form-item>
          <el-form-item :label="t('ui.kernel.print_design.is_default')">
            <el-switch v-model="draft.isDefault" />
          </el-form-item>
          <div class="print-page__actions">
            <el-button :loading="previewing" data-test="preview" @click="preview">
              {{ t('ui.kernel.print_design.preview') }}
            </el-button>
            <el-button
              v-if="selectedId"
              v-permission="'kernel.print_template.manage'"
              type="danger"
              plain
              @click="remove"
            >
              {{ t('common.action.delete') }}
            </el-button>
            <el-button
              v-permission="'kernel.print_template.manage'"
              type="primary"
              :loading="saving"
              data-test="save"
              @click="save"
            >
              {{ t('common.action.save') }}
            </el-button>
          </div>
        </el-form>
        <PrintDesigner v-model="draft.layout" :fields="fields" :errors="layoutErrors" />
      </div>
    </div>
    <el-dialog
      :model-value="previewUrl !== null"
      :title="t('ui.kernel.print_design.preview_title')"
      width="70%"
      top="4vh"
      @close="closePreview"
    >
      <iframe
        v-if="previewUrl"
        class="print-page__frame"
        :src="previewUrl"
        :title="t('ui.kernel.print_design.preview_title')"
      />
      <div class="print-page__hint">{{ t('ui.kernel.print_design.preview_hint') }}</div>
    </el-dialog>
  </el-card>
</template>

<style scoped>
.print-page__toolbar {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  align-items: center;
  margin-bottom: var(--el-spacing-md, 12px);
}

.print-page__object {
  width: 240px;
}

.print-page {
  display: flex;
  gap: var(--el-spacing-lg, 24px);
  min-height: 320px;
}

.print-page__side {
  flex: none;
  width: 200px;
}

.print-page__list {
  margin-top: var(--el-spacing-sm, 8px);
}

.print-page__main {
  flex: 1;
  min-width: 0;
}

.print-page__tag {
  margin-left: var(--el-spacing-sm, 8px);
}

.print-page__head {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-start;
}

.print-page__actions {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  margin-left: auto;
}

.print-page__hint {
  font-size: var(--el-font-size-extra-small);
  line-height: 1.5;
  color: var(--el-text-color-secondary);
}

.print-page__frame {
  width: 100%;
  height: 70vh;
  border: 0;
}
</style>
