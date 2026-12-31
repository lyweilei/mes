<script setup lang="ts">
// 布局预览弹窗（FE-322）：显示后端渲染的 PDF（预览与正式打印走同一套渲染），标「共 N 页」，
// 「测试打印」调浏览器打印，用来核对打印机、纸张与边距。示例数据由后端按字段类型生成。
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'

defineProps<{
  /** PDF 的临时地址；`null` 表示不显示 */
  url: string | null
  /** 总页数；读不出来时省略 */
  pages?: number | null
}>()
const emit = defineEmits<{ close: [] }>()

const { t } = useI18n()
const frame = ref<HTMLIFrameElement | null>(null)

function testPrint(): void {
  frame.value?.contentWindow?.focus()
  frame.value?.contentWindow?.print()
}
</script>

<template>
  <el-dialog
    :model-value="url !== null"
    :title="t('ui.kernel.print_designer.preview_title')"
    width="70%"
    top="4vh"
    append-to-body
    @close="emit('close')"
  >
    <div class="tw:flex tw:items-center tw:gap-ui-sm tw:mb-ui-sm">
      <span v-if="pages" class="tw:font-bold" data-test="preview-pages">
        {{ t('ui.kernel.print_designer.preview_pages', { count: pages }) }}
      </span>
      <span class="tw:text-ui-xs tw:text-muted">{{
        t('ui.kernel.print_designer.preview_hint')
      }}</span>
      <el-popover placement="bottom" :width="320" trigger="hover">
        <template #reference>
          <el-link type="primary" underline="never" class="tw:ml-auto">
            {{ t('ui.kernel.print_designer.print_settings') }}
          </el-link>
        </template>
        <div class="tw:text-ui-xs tw:leading-[1.6]">
          {{ t('ui.kernel.print_designer.print_settings_hint') }}
        </div>
      </el-popover>
    </div>
    <iframe
      v-if="url"
      ref="frame"
      class="pv__frame"
      :src="url"
      :title="t('ui.kernel.print_designer.preview_title')"
    />
    <template #footer>
      <el-button data-test="preview-close" @click="emit('close')">
        {{ t('common.action.close') }}
      </el-button>
      <el-button type="primary" data-test="test-print" @click="testPrint">
        {{ t('ui.kernel.print_designer.test_print') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.pv__frame {
  @apply tw:w-full tw:h-[64vh] tw:[border:0];
}
</style>
