<script setup lang="ts">
// 展示格式（FE-322）：默认 / 数字 / 日期（/ 二维码 / 图片，视调用处而定）。
// 数字：千分位与中文大写互斥，大写只有金额类字段可用；日期：8 种展示形式；列还可设小数位数、小计、合计。
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

export interface FormatValue {
  format?: string | null
  dateForm?: string | null
  thousands?: boolean | null
  uppercase?: boolean | null
  decimals?: number | null
  subtotal?: boolean | null
  total?: boolean | null
}

// 第三种形式含「年月日」三个汉字：值要原样传给后端，源码里不写中文字面量
const CJK = String.fromCharCode(0x5e74, 0x6708, 0x65e5)
const DATE_FORMS = [
  'yyyy-MM-dd',
  'yyyy/MM/dd',
  `yyyy${CJK[0]}MM${CJK[1]}dd${CJK[2]}`,
  'yyyy-MM-dd HH:mm:ss',
  'yyyy-MM-dd HH:mm',
  'MM-dd HH:mm',
  'HH:mm:ss',
  'HH:mm',
] as const

const props = defineProps<{
  value: FormatValue
  formats: readonly string[]
  /** 内容绑定的是金额类字段 */
  money: boolean
  /** 动态列表的列：小数位数、小计、合计 */
  column?: boolean
}>()
const emit = defineEmits<{ change: [changes: FormatValue] }>()

const { t } = useI18n()
const format = computed(() => props.value.format ?? 'default')
const hasDecimals = computed(() => props.value.decimals != null)

/** 换格式时清掉旧格式的专属设置，免得后端按「格式与设置不符」拒绝 */
function setFormat(next: string): void {
  emit('change', {
    format: next,
    dateForm: null,
    thousands: null,
    uppercase: null,
    decimals: null,
    subtotal: null,
    total: null,
  })
}
</script>

<template>
  <div class="ff">
    <el-form-item :label="t('ui.kernel.print_designer.format')">
      <el-select :model-value="format" data-test="format" @change="setFormat">
        <el-option
          v-for="item in formats"
          :key="item"
          :value="item"
          :label="t(`ui.kernel.print_designer.format_${item}`)"
        />
      </el-select>
    </el-form-item>

    <el-form-item v-if="format === 'date'" :label="t('ui.kernel.print_designer.date_form')">
      <el-select
        :model-value="value.dateForm ?? DATE_FORMS[0]"
        data-test="date-form"
        @change="(v: string) => emit('change', { dateForm: v })"
      >
        <el-option v-for="item in DATE_FORMS" :key="item" :value="item" :label="item" />
      </el-select>
    </el-form-item>

    <template v-if="format === 'number'">
      <el-form-item>
        <el-checkbox
          :model-value="value.thousands === true"
          :disabled="value.uppercase === true"
          data-test="thousands"
          @change="(v) => emit('change', { thousands: !!v })"
        >
          {{ t('ui.kernel.print_designer.thousands') }}
        </el-checkbox>
        <el-checkbox
          :model-value="value.uppercase === true"
          :disabled="!money || value.thousands === true"
          data-test="uppercase"
          @change="(v) => emit('change', { uppercase: !!v })"
        >
          {{ t('ui.kernel.print_designer.uppercase') }}
        </el-checkbox>
      </el-form-item>
      <template v-if="column">
        <el-form-item>
          <el-checkbox
            :model-value="hasDecimals"
            data-test="decimals-on"
            @change="(v) => emit('change', { decimals: v ? 2 : null })"
          >
            {{ t('ui.kernel.print_designer.decimals') }}
          </el-checkbox>
          <el-input-number
            v-if="hasDecimals"
            :model-value="value.decimals ?? 2"
            :min="0"
            :max="6"
            :controls="false"
            class="tw:ml-ui-sm tw:w-[80px]"
            data-test="decimals"
            @change="(v) => emit('change', { decimals: v ?? 2 })"
          />
        </el-form-item>
        <el-form-item>
          <el-checkbox
            :model-value="value.subtotal === true"
            data-test="subtotal"
            @change="(v) => emit('change', { subtotal: !!v })"
          >
            {{ t('ui.kernel.print_designer.subtotal') }}
          </el-checkbox>
          <el-checkbox
            :model-value="value.total === true"
            data-test="total"
            @change="(v) => emit('change', { total: !!v })"
          >
            {{ t('ui.kernel.print_designer.total') }}
          </el-checkbox>
        </el-form-item>
      </template>
    </template>
  </div>
</template>
