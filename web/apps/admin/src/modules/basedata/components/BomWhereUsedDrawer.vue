<script setup lang="ts">
import type { BomWhereUsedResponse, LookupItem } from '@mes/api-client'
import { ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

import { BOM_STATUS_LIST } from '../pages/bom-api'

/** 物料反查（F-B06）：某物料被哪些 BOM 使用，可向上多级；物料可在抽屉内改选 */
const props = defineProps<{ materialId: string | null; materialLabel: string }>()
const open = defineModel<boolean>('open', { required: true })

const { t } = useI18n()
const api = useApi()
const PAGE_SIZE = 20
const EMPTY_KEYWORD = String()

const material = ref<string | null>(null)
const options = ref<LookupItem[]>([])
const levels = ref(1)
const status = ref<string | undefined>(undefined)
const page = ref(1)
const loading = ref(false)
const searching = ref(false)
const result = shallowRef<BomWhereUsedResponse | null>(null)

let sequence = 0
let searchNo = 0

async function searchMaterials(keyword: string): Promise<void> {
  const no = ++searchNo
  searching.value = true
  try {
    const found = await api.basedata.lookupMaterials(keyword, undefined, 1, PAGE_SIZE)
    if (no === searchNo) {
      options.value = found.items
    }
  } catch (error) {
    if (no === searchNo) {
      notifyError(error, t)
    }
  } finally {
    if (no === searchNo) {
      searching.value = false
    }
  }
}

/** 打开下拉时还没有候选就先取一页，免得用户必须先输入关键字 */
function onDropdown(visible: boolean): void {
  if (visible && options.value.length === 0) {
    void searchMaterials(EMPTY_KEYWORD)
  }
}

async function load(): Promise<void> {
  // 先让进行中的请求作废：没有物料可查时也要，否则上一次抽屉的旧结果会在重新打开后出现
  const current = ++sequence
  if (material.value === null) {
    result.value = null
    loading.value = false
    return
  }
  loading.value = true
  try {
    const data = await api.basedata.getBomWhereUsed(
      material.value,
      levels.value,
      status.value,
      page.value,
      PAGE_SIZE,
    )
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

function search(): void {
  page.value = 1
  void load()
}

function changePage(value: number): void {
  page.value = value
  void load()
}

watch(
  open,
  (value) => {
    if (!value) {
      return
    }
    levels.value = 1
    status.value = undefined
    page.value = 1
    result.value = null
    material.value = props.materialId
    options.value =
      props.materialId === null ? [] : [{ id: props.materialId, label: props.materialLabel }]
    void load()
  },
  { immediate: true },
)
</script>

<template>
  <el-drawer
    v-model="open"
    :title="t('ui.basedata.bom.where_used.title')"
    size="960px"
    destroy-on-close
  >
    <el-form inline class="where-used__bar" @submit.prevent="search">
      <el-form-item :label="t('ui.basedata.bom.where_used.material')">
        <el-select
          v-model="material"
          class="where-used__material"
          filterable
          remote
          clearable
          :remote-method="searchMaterials"
          :loading="searching"
          :placeholder="t('ui.basedata.bom.where_used.material_placeholder')"
          @visible-change="onDropdown"
        >
          <el-option v-for="item in options" :key="item.id" :label="item.label" :value="item.id" />
        </el-select>
      </el-form-item>
      <el-form-item :label="t('ui.basedata.bom.where_used.levels')">
        <el-input-number v-model="levels" :min="1" :max="20" :step="1" />
      </el-form-item>
      <el-form-item :label="t('ui.basedata.bom.where_used.status')">
        <el-select v-model="status" clearable class="where-used__status">
          <el-option
            v-for="value in BOM_STATUS_LIST"
            :key="value"
            :label="t(`enum.basedata.bom_status.${value}`)"
            :value="value"
          />
        </el-select>
      </el-form-item>
      <el-form-item>
        <el-button
          type="primary"
          native-type="submit"
          :disabled="material === null"
          :loading="loading"
        >
          {{ t('common.action.search') }}
        </el-button>
      </el-form-item>
    </el-form>

    <el-table
      v-loading="loading"
      :data="result?.items ?? []"
      :empty-text="
        t(
          material === null
            ? 'ui.basedata.bom.where_used.pick_first'
            : 'ui.basedata.bom.where_used.empty',
        )
      "
    >
      <el-table-column
        prop="level"
        :label="t('ui.basedata.bom.where_used.column.level')"
        width="70"
      />
      <el-table-column
        prop="bomCode"
        :label="t('ui.basedata.bom.where_used.column.bom_code')"
        min-width="140"
      />
      <el-table-column
        prop="versionNo"
        :label="t('ui.basedata.bom.where_used.column.version_no')"
        width="90"
      />
      <el-table-column :label="t('ui.basedata.bom.where_used.column.status')" width="100">
        <template #default="{ row }">{{ t(`enum.basedata.bom_status.${row.status}`) }}</template>
      </el-table-column>
      <el-table-column :label="t('ui.basedata.bom.where_used.column.parent')" min-width="200">
        <template #default="{ row }"
          >{{ row.parentMaterialCode }} {{ row.parentMaterialName }}</template
        >
      </el-table-column>
      <el-table-column
        prop="lineNo"
        :label="t('ui.basedata.bom.where_used.column.line_no')"
        width="70"
      />
      <el-table-column
        prop="qty"
        :label="t('ui.basedata.bom.where_used.column.qty')"
        width="100"
        align="right"
      />
      <el-table-column
        prop="lossRate"
        :label="t('ui.basedata.bom.where_used.column.loss_rate')"
        width="110"
        align="right"
      />
      <el-table-column :label="t('ui.basedata.bom.where_used.column.key_part')" width="80">
        <template #default="{ row }">
          <template v-if="row.isKeyPart">{{ t('ui.basedata.bom.flag.yes') }}</template>
        </template>
      </el-table-column>
    </el-table>
    <el-pagination
      v-if="result && result.total > PAGE_SIZE"
      class="where-used__pager"
      layout="total, prev, pager, next"
      :total="result.total"
      :page-size="PAGE_SIZE"
      :current-page="page"
      @current-change="changePage"
    />
  </el-drawer>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.where-used__material {
  @apply tw:w-[260px];
}

.where-used__status {
  @apply tw:w-[120px];
}

.where-used__pager {
  @apply tw:mt-[var(--el-component-size-small,_12px)] tw:justify-end;
}
</style>
