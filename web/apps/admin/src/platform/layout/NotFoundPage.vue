<script setup lang="ts">
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
</script>

<template>
  <el-result icon="warning" :title="t('common.page.not_found')">
    <template #extra>
      <router-link to="/">
        <el-button type="primary">{{ t('common.action.back_home') }}</el-button>
      </router-link>
    </template>
  </el-result>
</template>
