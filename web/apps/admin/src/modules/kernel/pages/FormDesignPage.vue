<script setup lang="ts">
// 表单设计（FE-108，F-K02）：选业务对象 → 该对象的多套表单 → 编辑名称 / 默认 / 适用角色 / 列数，
// 分组、字段顺序、隐藏、只读、跨列、默认值。用户拿到哪套表单由后端按角色选定（ADR 0043 #5）；
// 保存后下一次打开表单即生效。对象有明细子表时（由业务模块声明，ADR 0057），列的顺序、隐藏、只读、列宽、默认值也在此设计。
import { useI18n } from 'vue-i18n'

import FormDetailEditor from '../components/FormDetailEditor.vue'
import FormLayoutEditor from '../components/FormLayoutEditor.vue'
import { MAX_COLUMNS, MAX_FORM_NAME_LENGTH } from '../components/form-draft'
import { useFormDesigner } from '../components/useFormDesigner'

const { t } = useI18n()
const {
  objects,
  objectCode,
  fields,
  forms,
  roles,
  declared,
  detailFields,
  selectedId,
  draft,
  loading,
  failed,
  saving,
  errors,
  objectLabel,
  roleName,
  load,
  loadObject,
  select,
  startCreate,
  onColumnsChanged,
  save,
  remove,
} = useFormDesigner()

const columnOptions = Array.from({ length: MAX_COLUMNS }, (_, index) => index + 1)

void load()
</script>

<template>
  <el-card role="region" :aria-label="t('ui.kernel.form_design.title')">
    <div class="form-design__toolbar tw:flex tw:gap-ui-sm tw:items-center tw:mb-ui-md">
      <span>{{ t('ui.kernel.field_manage.object') }}</span>
      <el-select v-model="objectCode" class="form-design__object" @change="loadObject()">
        <el-option
          v-for="item in objects"
          :key="item.code"
          :value="item.code"
          :label="objectLabel(item.code)"
        />
      </el-select>
    </div>
    <el-result v-if="failed" icon="error" :title="t('ui.kernel.form_design.load_failed')">
      <template #extra>
        <el-button type="primary" @click="load()">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <div v-else v-loading="loading" class="form-design">
      <div class="form-design__side tw:flex-none tw:w-[220px]">
        <el-button v-permission="'kernel.form.manage'" type="primary" @click="startCreate">
          {{ t('ui.kernel.form_design.create') }}
        </el-button>
        <el-menu class="form-design__list" :default-active="selectedId ?? ''">
          <el-menu-item
            v-for="form in forms"
            :key="form.id"
            :index="form.id"
            @click="select(form.id)"
          >
            <span>{{ form.name }}</span>
            <el-tag v-if="form.isDefault" size="small" type="success" class="form-design__tag">
              {{ t('ui.kernel.form_design.default') }}
            </el-tag>
          </el-menu-item>
        </el-menu>
        <div
          v-if="forms.length === 0"
          class="form-design__hint tw:w-full tw:text-ui-xs tw:leading-[1.5] tw:text-muted"
        >
          {{ t('ui.kernel.form_design.builtin_hint') }}
        </div>
      </div>
      <div class="form-design__main tw:flex-1 tw:min-w-0">
        <div class="form-design__actions tw:flex tw:gap-ui-sm tw:justify-end tw:mb-ui-sm">
          <el-button
            v-if="selectedId"
            v-permission="'kernel.form.manage'"
            type="danger"
            plain
            @click="remove"
          >
            {{ t('common.action.delete') }}
          </el-button>
          <el-button
            v-permission="'kernel.form.manage'"
            type="primary"
            :loading="saving"
            @click="save"
          >
            {{ t('common.action.save') }}
          </el-button>
        </div>
        <el-form label-width="110px" @submit.prevent>
          <el-form-item
            :label="t('ui.kernel.form_design.name')"
            :error="errors.get('name')"
            required
          >
            <el-input v-model="draft.name" :maxlength="MAX_FORM_NAME_LENGTH" />
          </el-form-item>
          <el-form-item :label="t('ui.kernel.form_design.columns')" :error="errors.get('columns')">
            <el-select v-model="draft.columns" @change="onColumnsChanged">
              <el-option
                v-for="n in columnOptions"
                :key="n"
                :value="n"
                :label="t('ui.kernel.form_design.columns_n', { n })"
              />
            </el-select>
          </el-form-item>
          <el-form-item :label="t('ui.kernel.form_design.is_default')">
            <el-switch v-model="draft.isDefault" />
            <div class="form-design__hint tw:w-full tw:text-ui-xs tw:leading-[1.5] tw:text-muted">
              {{ t('ui.kernel.form_design.is_default_hint') }}
            </div>
          </el-form-item>
          <el-form-item :label="t('ui.kernel.form_design.roles')" :error="errors.get('roleIds')">
            <el-select v-model="draft.roleIds" multiple clearable>
              <el-option
                v-for="role in roles"
                :key="role.id"
                :value="role.id"
                :label="roleName(role)"
              />
            </el-select>
            <div class="form-design__hint tw:w-full tw:text-ui-xs tw:leading-[1.5] tw:text-muted">
              {{ t('ui.kernel.form_design.roles_hint') }}
            </div>
          </el-form-item>
          <FormLayoutEditor v-model="draft" :fields="fields" :errors="errors" />
          <FormDetailEditor
            v-model="draft.details"
            :declared="declared"
            :fields="detailFields"
            :errors="errors"
          />
        </el-form>
      </div>
    </div>
  </el-card>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.form-design__object {
  @apply tw:w-[240px];
}

.form-design {
  @apply tw:flex tw:gap-ui-lg tw:min-h-[320px];
}

.form-design__list {
  @apply tw:mt-ui-sm;
}

.form-design__tag {
  @apply tw:ml-ui-sm;
}
</style>
