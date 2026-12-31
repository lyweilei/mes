<script setup lang="ts">
// 顶栏「打印模板」按钮（FE-323）：用户头像左侧；只在登记了打印对象的页面显示，且需要打印模板设计权限。
import { Printer } from '@element-plus/icons-vue'
import { computed, defineAsyncComponent, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { usePermissionStore } from '@/platform/permission/permission.store'

// 对话框连同设计器较重，点开时才加载，外壳布局不背这份体积
const PrintTemplateDialog = defineAsyncComponent(() => import('./PrintTemplateDialog.vue'))

const props = defineProps<{ objectCode: string | null }>()

const { t } = useI18n()
const permissions = usePermissionStore()
const open = ref(false)
const visible = computed(
  () => props.objectCode !== null && permissions.can('kernel.print_template.manage'),
)
</script>

<template>
  <span v-if="visible" class="tw:inline-flex">
    <el-button :icon="Printer" data-test="print-template-button" @click="open = true">
      {{ t('ui.kernel.print_templates.button') }}
    </el-button>
    <PrintTemplateDialog v-if="open && objectCode" v-model:open="open" :object-code="objectCode" />
  </span>
</template>
