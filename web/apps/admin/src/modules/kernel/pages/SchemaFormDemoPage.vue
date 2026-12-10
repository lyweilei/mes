<script setup lang="ts">
// 仅开发环境：用契约样例开发与演示 Schema 表单渲染器（FE-005；BE-009 完成后改为联调真实接口）
import formSample from '@contracts/material.form.json'
import problemSample from '@contracts/material.validation-problem.json'
import recordSample from '@contracts/material.record.json'
import {
  createFormValues,
  toSaveRequest,
  type FieldError,
  type FormMode,
  type FormSchema,
  type RecordData,
} from '@mes/shared'
import { computed, ref, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'

import SfForm from '@/platform/schema-form/SfForm.vue'

const { t } = useI18n()

const MODES: FormMode[] = ['create', 'edit', 'view']
const record = recordSample as unknown as RecordData

const mode = ref<FormMode>('edit')
const schema = computed<FormSchema>(() => ({
  ...(formSample as unknown as FormSchema),
  mode: mode.value,
}))
const isNew = computed(() => mode.value === 'create')
const values = ref(createFormValues(schema.value, record))
const form = useTemplateRef<InstanceType<typeof SfForm>>('form')
const valid = ref<boolean | null>(null)

const payload = computed(() =>
  JSON.stringify(
    toSaveRequest(schema.value, values.value, isNew.value ? null : record.version),
    null,
    2,
  ),
)

function reset() {
  values.value = createFormValues(schema.value, isNew.value ? undefined : record)
  valid.value = null
  form.value?.clearErrors()
}

function validate() {
  valid.value = form.value?.validate() ?? null
}

function showServerErrors() {
  valid.value = null
  form.value?.setErrors((problemSample as { errors: FieldError[] }).errors)
}
</script>

<template>
  <el-card :header="t('ui.kernel.schema_form_demo.title')">
    <div class="demo-toolbar">
      <el-radio-group v-model="mode" @change="reset">
        <el-radio-button v-for="item in MODES" :key="item" :value="item">
          {{ t(`ui.kernel.schema_form_demo.mode.${item}`) }}
        </el-radio-button>
      </el-radio-group>
      <el-button type="primary" @click="validate">
        {{ t('ui.kernel.schema_form_demo.action.validate') }}
      </el-button>
      <el-button @click="showServerErrors">
        {{ t('ui.kernel.schema_form_demo.action.server_errors') }}
      </el-button>
      <el-button @click="reset">{{ t('ui.kernel.schema_form_demo.action.reset') }}</el-button>
      <el-tag v-if="valid" type="success">{{ t('ui.kernel.schema_form_demo.valid') }}</el-tag>
    </div>
    <SfForm
      ref="form"
      v-model="values"
      :schema="schema"
      :display="isNew ? null : record.display"
      :original="isNew ? null : record.values"
    />
    <el-divider content-position="left">{{ t('ui.kernel.schema_form_demo.payload') }}</el-divider>
    <pre class="demo-payload">{{ payload }}</pre>
  </el-card>
</template>

<style scoped>
.demo-toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: var(--el-component-size-small);
  align-items: center;
  margin-bottom: var(--el-component-size);
}

.demo-payload {
  margin: 0;
  font-size: var(--el-font-size-extra-small);
  color: var(--el-text-color-regular);
}
</style>
