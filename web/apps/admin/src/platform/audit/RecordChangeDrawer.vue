<script setup lang="ts">
import { useI18n } from 'vue-i18n'

import RecordChangeLog from './RecordChangeLog.vue'

/** 在抽屉里显示一条记录的变更记录；列表页的行操作「变更记录」用它，详情页可直接嵌 `RecordChangeLog` */
defineProps<{ objectCode: string; recordId: string | null; hideCreate?: boolean }>()
const open = defineModel<boolean>('open', { required: true })

const { t } = useI18n()
</script>

<template>
  <el-drawer
    v-model="open"
    :title="t('ui.kernel.audit.record_title')"
    size="520px"
    destroy-on-close
  >
    <RecordChangeLog
      v-if="recordId"
      :object-code="objectCode"
      :record-id="recordId"
      :hide-create="hideCreate"
    />
  </el-drawer>
</template>
