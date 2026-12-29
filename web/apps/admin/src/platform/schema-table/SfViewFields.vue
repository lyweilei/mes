<script setup lang="ts">
import { Close, Document, MoreFilled, Paperclip, Search } from '@element-plus/icons-vue'
import type { ListColumn, ListSchema } from '@mes/shared'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
const props = defineProps<{
  schema: ListSchema
  section: 'permissions' | 'columns'
  batch?: boolean
  titles: Map<string, string>
}>()
const allowed = defineModel<string[]>('allowed', { required: true })
const columns = defineModel<ListColumn[]>('columns', { required: true })
const keys = [...props.titles.keys()]
const { t } = useI18n()
const label = (key: string) => t('ui.kernel.schema_table.view.' + key)
const permissionSearch = ref('')
const search = ref('')
const selectedSearch = ref('')
function matches(key: string, query: string) {
  return props.titles.get(key)?.toLowerCase().includes(query.trim().toLowerCase())
}
const available = computed(() => allowed.value.filter((key) => matches(key, search.value)))
const chosen = (key: string) => columns.value.some((c) => c.key === key)
const allChecked = computed(() => available.value.length > 0 && available.value.every(chosen))
function grant(next: string[]) {
  allowed.value = keys.filter((key) => next.includes(key))
  columns.value = columns.value.filter((c) => next.includes(c.key))
}
function toggle(targets: string[], enabled: boolean) {
  if (!enabled) columns.value = columns.value.filter((c) => !targets.includes(c.key))
  else
    columns.value = [
      ...columns.value,
      ...targets
        .filter((key) => !chosen(key))
        .map((key) => ({ key, width: props.schema.columns.find((c) => c.key === key)?.width })),
    ]
}
function pin(column: ListColumn) {
  column.fixed = column.fixed ? null : 'left'
  columns.value.sort((a, b) => Number(b.fixed === 'left') - Number(a.fixed === 'left'))
}
let source = -1
function move<T>(items: T[], index: number) {
  if (source < 0 || source === index) return
  const [item] = items.splice(source, 1)
  if (item) items.splice(index, 0, item)
  source = -1
}
</script>
<template>
  <template v-if="section === 'permissions'">
    <p>{{ label('permissions_hint') }}</p>
    <el-button size="small" @click="grant(keys)">{{ label('open_all') }}</el-button><el-button
      size="small"
      @click="grant([])"
      >{{ label('close_all') }}</el-button
    >
    <el-input
      v-model="permissionSearch"
      class="permission-search"
      :prefix-icon="Search"
      :placeholder="label('field_search')"
      clearable
    />
    <div
      v-for="key in keys.filter((k) => matches(k, permissionSearch))"
      :key="key"
      class="field-row"
      :data-permission="key"
    >
      <el-switch
        :model-value="allowed.includes(key)"
        size="small"
        :aria-label="titles.get(key)"
        @change="grant($event ? [...allowed, key] : allowed.filter((k) => k !== key))"
      />
      <el-icon><Document /></el-icon>{{ titles.get(key) }}
    </div>
  </template>
  <template v-else-if="section === 'columns'">
    <p v-if="!batch">{{ label('columns_hint') }}</p>
    <div class="panes">
      <div class="pane">
        <header>
          {{ t('ui.kernel.schema_table.view.all_fields', { count: allowed.length })
          }}<el-checkbox
            v-if="!batch"
            :model-value="allChecked"
            @change="toggle(available, Boolean($event))"
            >{{ label('select_all') }}</el-checkbox
          >
        </header>
        <el-input
          v-model="search"
          clearable
          :prefix-icon="Search"
          :placeholder="label('field_search')"
        />
        <div class="field-list">
          <el-checkbox
            v-if="batch"
            class="select-all"
            :model-value="allChecked"
            @change="toggle(available, Boolean($event))"
            >{{ label('select_all') }}</el-checkbox
          >
          <el-checkbox
            v-for="key in available"
            :key="key"
            :data-option="key"
            :model-value="chosen(key)"
            @change="toggle([key], Boolean($event))"
            ><el-icon v-if="batch"><Document /></el-icon> {{ titles.get(key) }}</el-checkbox
          >
        </div>
      </div>
      <div class="pane">
        <header>
          {{ t('ui.kernel.schema_table.view.chosen', { count: columns.length }) }}
        </header>
        <el-input
          v-model="selectedSearch"
          clearable
          :prefix-icon="Search"
          :placeholder="label('selected_search')"
        />
        <div class="field-list">
          <div
            v-for="(column, i) in columns"
            v-show="matches(column.key, selectedSearch)"
            :key="column.key"
            class="field-row"
            :data-chosen="column.key"
            draggable="true"
            @dragstart="source = i"
            @dragend="source = -1"
            @dragover.prevent
            @drop.prevent="move(columns, i)"
          >
            <el-icon class="grip"><MoreFilled /></el-icon
            ><el-icon v-if="batch"><Document /></el-icon><span>{{ titles.get(column.key) }}</span>
            <el-button
              link
              :type="column.fixed ? 'primary' : 'default'"
              :title="
                t(
                  column.fixed
                    ? 'ui.kernel.schema_table.column.unfreeze'
                    : 'ui.kernel.schema_table.column.fixed_left',
                )
              "
              :icon="Paperclip"
              @click="pin(column)"
            />
            <el-button
              link
              :icon="Close"
              :title="t('common.action.delete')"
              @click="toggle([column.key], false)"
            />
          </div>
        </div>
      </div>
    </div>
  </template>
</template>
<style scoped>
p {
  margin: -8px 0 16px;
  color: var(--el-text-color-secondary);
  font-size: var(--el-font-size-small);
}

.permission-search {
  margin: 12px 0 8px;
}
.field-row,
header {
  display: flex;
  align-items: center;
  gap: 8px;
  min-height: 36px;
}
.field-row span {
  flex: 1;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.field-row .el-button {
  margin: 0;
}
.grip {
  cursor: grab;
  color: var(--el-text-color-placeholder);
  transform: rotate(90deg);
}
.panes {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
  height: calc(100% - 80px);
  min-height: 240px;
}
.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;
}
header {
  justify-content: space-between;
  padding: 0 8px;
}
.field-list {
  flex: 1;
  overflow: auto;
  border: 1px solid var(--el-border-color);
  border-top: none;
  padding: 0 10px;
  border-radius: 0 0 6px 6px;
}
.select-all {
  border-bottom: 1px solid var(--el-border-color-light);
}
.field-list .el-checkbox {
  display: flex;
  height: 36px;
  margin: 0;
}
</style>
