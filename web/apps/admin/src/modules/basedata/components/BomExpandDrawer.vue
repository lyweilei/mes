<script setup lang="ts">
import type { BomExpandResponse } from '@mes/api-client'
import { computed, ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

import { buildBomTree, flattenBomTree, isValidBaseQuantity } from '../pages/bom-tree'

/** BOM 多级展开（F-B06）：树形 / 平铺切换，可调展开层数与数量基数；累计用量由服务端按单位精度舍入后给出 */
const props = defineProps<{ bomId: string | null; bomCode: string }>()
const open = defineModel<boolean>('open', { required: true })

const { t } = useI18n()
const api = useApi()

const DEFAULT_LEVELS = 10
const MAX_LEVELS = 20

const view = ref<'tree' | 'flat'>('tree')
const levels = ref(DEFAULT_LEVELS)
const quantity = ref('1')
const loading = ref(false)
const result = shallowRef<BomExpandResponse | null>(null)

const quantityValid = computed(() => isValidBaseQuantity(quantity.value))
const tree = computed(() => buildBomTree(result.value?.nodes ?? []))
const flat = computed(() => flattenBomTree(tree.value))
const hasTruncated = computed(() => (result.value?.nodes ?? []).some((node) => node.truncated))

/** 只采用最后一次请求的结果 */
let sequence = 0

async function load(): Promise<void> {
  if (props.bomId === null || !quantityValid.value) {
    return
  }
  const current = ++sequence
  loading.value = true
  try {
    const data = await api.basedata.expandBom(props.bomId, levels.value, quantity.value)
    if (current === sequence) {
      result.value = data
    }
  } catch (error) {
    if (current === sequence) {
      result.value = null
      notifyError(error, t)
    }
  } finally {
    if (current === sequence) {
      loading.value = false
    }
  }
}

watch(
  open,
  (value) => {
    if (value) {
      levels.value = DEFAULT_LEVELS
      quantity.value = '1'
      result.value = null
      void load()
    }
  },
  { immediate: true },
)
</script>

<template>
  <el-drawer
    v-model="open"
    :title="t('ui.basedata.bom.expand.title', { code: bomCode })"
    size="960px"
    destroy-on-close
  >
    <el-form inline class="bom-expand__bar" @submit.prevent="load">
      <el-form-item :label="t('ui.basedata.bom.expand.levels')">
        <el-input-number v-model="levels" :min="1" :max="MAX_LEVELS" :step="1" />
      </el-form-item>
      <el-form-item
        :label="t('ui.basedata.bom.expand.quantity')"
        :error="quantityValid ? '' : t('ui.basedata.bom.expand.quantity_invalid')"
      >
        <el-input v-model="quantity" class="bom-expand__quantity" inputmode="decimal" />
      </el-form-item>
      <el-form-item>
        <el-button
          type="primary"
          native-type="submit"
          :disabled="!quantityValid"
          :loading="loading"
        >
          {{ t('ui.basedata.bom.expand.apply') }}
        </el-button>
      </el-form-item>
      <el-form-item class="bom-expand__view">
        <el-radio-group v-model="view">
          <el-radio-button value="tree">{{
            t('ui.basedata.bom.expand.mode.tree')
          }}</el-radio-button>
          <el-radio-button value="flat">{{
            t('ui.basedata.bom.expand.mode.flat')
          }}</el-radio-button>
        </el-radio-group>
      </el-form-item>
    </el-form>

    <p
      v-if="result"
      class="bom-expand__root tw:m-[0_0_var(--el-component-size-small,_8px)] tw:[font-weight:var(--el-font-weight-primary,_500)]"
    >
      {{ result.parentMaterialCode }} {{ result.parentMaterialName }}
    </p>
    <el-alert
      v-if="hasTruncated"
      type="info"
      show-icon
      :closable="false"
      :title="t('ui.basedata.bom.expand.truncated')"
      class="bom-expand__truncated"
    />

    <el-table
      v-if="view === 'tree'"
      :key="'tree'"
      v-loading="loading"
      :data="tree"
      row-key="key"
      default-expand-all
      :empty-text="t('ui.basedata.bom.expand.empty')"
    >
      <el-table-column
        prop="materialCode"
        :label="t('ui.basedata.bom.expand.column.code')"
        min-width="200"
      />
      <el-table-column
        prop="materialName"
        :label="t('ui.basedata.bom.expand.column.name')"
        min-width="140"
      />
      <el-table-column
        prop="spec"
        :label="t('ui.basedata.bom.expand.column.spec')"
        min-width="120"
      />
      <el-table-column prop="uomName" :label="t('ui.basedata.bom.expand.column.uom')" width="80" />
      <el-table-column
        prop="qty"
        :label="t('ui.basedata.bom.expand.column.qty')"
        width="100"
        align="right"
      />
      <el-table-column
        prop="lossRate"
        :label="t('ui.basedata.bom.expand.column.loss_rate')"
        width="110"
        align="right"
      />
      <el-table-column :label="t('ui.basedata.bom.expand.column.key_part')" width="80">
        <template #default="{ row }">
          <template v-if="row.isKeyPart">{{ t('ui.basedata.bom.flag.yes') }}</template>
        </template>
      </el-table-column>
      <el-table-column
        prop="cumulativeQty"
        :label="t('ui.basedata.bom.expand.column.cumulative_qty')"
        width="120"
        align="right"
      />
    </el-table>

    <el-table
      v-else
      :key="'flat'"
      v-loading="loading"
      :data="flat"
      row-key="key"
      :empty-text="t('ui.basedata.bom.expand.empty')"
    >
      <el-table-column prop="level" :label="t('ui.basedata.bom.expand.column.level')" width="70" />
      <el-table-column
        prop="materialCode"
        :label="t('ui.basedata.bom.expand.column.code')"
        min-width="160"
      />
      <el-table-column
        prop="materialName"
        :label="t('ui.basedata.bom.expand.column.name')"
        min-width="140"
      />
      <el-table-column
        prop="spec"
        :label="t('ui.basedata.bom.expand.column.spec')"
        min-width="120"
      />
      <el-table-column prop="uomName" :label="t('ui.basedata.bom.expand.column.uom')" width="80" />
      <el-table-column
        prop="qty"
        :label="t('ui.basedata.bom.expand.column.qty')"
        width="100"
        align="right"
      />
      <el-table-column
        prop="lossRate"
        :label="t('ui.basedata.bom.expand.column.loss_rate')"
        width="110"
        align="right"
      />
      <el-table-column :label="t('ui.basedata.bom.expand.column.key_part')" width="80">
        <template #default="{ row }">
          <template v-if="row.isKeyPart">{{ t('ui.basedata.bom.flag.yes') }}</template>
        </template>
      </el-table-column>
      <el-table-column
        prop="cumulativeQty"
        :label="t('ui.basedata.bom.expand.column.cumulative_qty')"
        width="120"
        align="right"
      />
    </el-table>
  </el-drawer>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.bom-expand__quantity {
  @apply tw:w-[140px];
}

.bom-expand__view {
  @apply tw:ml-auto tw:mr-0;
}

.bom-expand__truncated {
  @apply tw:mb-[var(--el-component-size-small,_8px)];
}
</style>
