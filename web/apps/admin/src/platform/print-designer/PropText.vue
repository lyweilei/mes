<script setup lang="ts">
// 文本与二维码的组件配置（FE-322）：内容（手输或插入字段）；文本另有展示格式、「二维码」勾选和文字样式。
import type { PrintElementV2, PrintFieldsDto } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import ContentInput from './ContentInput.vue'
import FormatFields from './FormatFields.vue'
import TextStyleFields from './TextStyleFields.vue'
import { isMoneyContent } from './field-tree'

const props = defineProps<{
  element: PrintElementV2
  fields: PrintFieldsDto
  errors: ReadonlyMap<string, string>
  path: string
}>()
const emit = defineEmits<{ patch: [changes: Partial<PrintElementV2>] }>()

const { t } = useI18n()
const isText = computed(() => props.element.type === 'text')
const money = computed(() => isMoneyContent(props.fields, props.element.content))
const error = (key: string): string | undefined => props.errors.get(`${props.path}.${key}`)
</script>

<template>
  <div class="pt">
    <el-form-item :label="t('ui.kernel.print_designer.content')">
      <ContentInput
        :model-value="element.content"
        :fields="fields"
        multiline
        :error="error('content')"
        @update:model-value="(v) => emit('patch', { content: v ?? '' })"
      />
    </el-form-item>
    <template v-if="isText">
      <FormatFields
        :value="element"
        :formats="['default', 'number', 'date']"
        :money="money"
        @change="(changes) => emit('patch', changes)"
      />
      <el-form-item>
        <el-checkbox
          :model-value="element.asQr === true"
          data-test="as-qr"
          @change="(v) => emit('patch', { asQr: !!v })"
        >
          {{ t('ui.kernel.print_designer.as_qr') }}
        </el-checkbox>
      </el-form-item>
      <TextStyleFields
        :value="element"
        :default-font-size="12"
        :error="error('fontSize')"
        @change="(changes) => emit('patch', changes)"
      />
    </template>
  </div>
</template>
