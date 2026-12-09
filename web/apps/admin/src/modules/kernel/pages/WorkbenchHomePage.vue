<script setup lang="ts">
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
</script>

<template>
  <el-empty :description="t('ui.kernel.workbench.welcome')" />
</template>
