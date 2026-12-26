<script setup lang="ts">
import { CircleCheckFilled, CircleCloseFilled } from '@element-plus/icons-vue'
import { watchEffect } from 'vue'

const notice = defineModel<{ type: 'success' | 'error'; text: string } | null>({ required: true })

watchEffect((onCleanup) => {
  if (!notice.value) return
  const timer = window.setTimeout(() => (notice.value = null), 3000)
  onCleanup(() => window.clearTimeout(timer))
})
</script>

<template>
  <div
    v-if="notice"
    class="login-page__notice tw:fixed tw:top-[10px] tw:left-1/2 tw:z-[2100] tw:-translate-x-1/2 tw:flex tw:items-center tw:gap-[12px] tw:box-border tw:w-max tw:max-w-[calc(100vw-24px)] tw:rounded-[6px] tw:border tw:border-solid tw:px-[20px] tw:py-[15px] tw:text-[14px] tw:leading-[20px] tw:shadow-[0_4px_16px_#0002] tw:pointer-events-none"
    :class="
      notice.type === 'error'
        ? 'tw:bg-[#fff7f7] tw:border-[#ffc2c2]'
        : 'tw:bg-[#f0fff8] tw:border-[#b7efd8]'
    "
    :role="notice.type === 'error' ? 'alert' : 'status'"
  >
    <el-icon :size="18" :color="notice.type === 'error' ? '#ff100a' : 'var(--el-color-primary)'">
      <component
        :is="notice.type === 'error' ? CircleCloseFilled : CircleCheckFilled"
        class="tw:fill-current! tw:stroke-none! tw:text-inherit!"
      />
    </el-icon>
    <span>{{ notice.text }}</span>
  </div>
</template>
