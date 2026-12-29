<script setup lang="ts">
import { Briefcase, Filter, List, Operation, Sort, Tickets } from '@element-plus/icons-vue'
import {
  buildFilters,
  filterOperatorsOf,
  type FilterDraft,
  type ListColumn,
  type ListSchema,
  type SortSpec,
} from '@mes/shared'
import { ElMessage } from 'element-plus'
import { ref, shallowRef } from 'vue'
import SfSortConditions from './SfSortConditions.vue'
import { useI18n } from 'vue-i18n'

import { fieldLabel } from '@/platform/schema-form/field-text'
import { useShellStore } from '@/platform/layout/shell.store'
import SfViewAudience from './SfViewAudience.vue'
import { pickableFields } from './table-columns'
import SfViewFields from './SfViewFields.vue'
import SfFilterPanel from './SfFilterPanel.vue'
import type { SavedView } from './types'

const props = defineProps<{
  schema: ListSchema
  view: SavedView
  saving: boolean
  canPublish: boolean
}>()
const emit = defineEmits<{ close: []; save: [view: SavedView] }>()
const { t } = useI18n()
const label = (key: string) => t('ui.kernel.schema_table.view.' + key)
const sections = {
  basic: Briefcase,
  permissions: Operation,
  columns: List,
  filter: Filter,
  sort: Sort,
}
const section = ref<keyof typeof sections>('basic')
const colors = [
  'var(--el-text-color-primary)',
  'var(--el-color-primary)',
  'var(--mes-link-color)',
  'var(--el-color-warning)',
  'var(--el-color-danger)',
]
const initial = props.view
const name = ref(initial.name)
const me = useShellStore().user?.userId
const audience = ref<string[] | null>(
  initial.scope === 'personal'
    ? me
      ? [me]
      : []
    : initial.settings?.audienceUserIds?.length
      ? [...initial.settings.audienceUserIds]
      : null,
)
const icon = ref(initial.settings?.icon ?? 0)
const height = ref(initial.settings?.rowHeight ?? 36)
const fields = pickableFields(props.schema)
const titles = new Map(fields.map((field) => [field.key, fieldLabel(t, field)]))
const keys = fields.map((field) => field.key)
const allowed = ref(keys.filter((key) => initial.settings?.allowedFields?.includes(key) ?? true))
const columns = ref<ListColumn[]>(
  initial.columns.filter((c) => allowed.value.includes(c.key)).map((c) => ({ ...c })),
)
const sortable = fields.filter((field) => field.sortable)
const groups = fields.filter(
  (field) => field.type === 'select' && filterOperatorsOf(field).includes('eq'),
)
const group = ref(groups.find((field) => field.key === initial.settings?.groupField)?.key ?? '')
const filters = shallowRef<FilterDraft[]>(
  (initial.filters ?? [])
    .filter((item) =>
      fields.some(
        (field) => field.key === item.field && filterOperatorsOf(field).includes(item.operator),
      ),
    )
    .map((item) => ({ ...item })),
)
const errors = ref<string[]>([])
const sort = ref<SortSpec[]>(
  (initial.sort ?? [])
    .filter((item) => sortable.some((field) => field.key === item.field))
    .map((item) => ({ ...item })),
)
function submit() {
  if (props.saving) return
  if (props.canPublish && audience.value?.length === 0) {
    section.value = 'basic'
    ElMessage.warning(t('ui.kernel.schema_table.audience.choose'))
    return
  }
  const personal =
    !props.canPublish ||
    (initial.scope === 'personal' && audience.value?.length === 1 && audience.value[0] === me)
  if (!name.value.trim()) {
    section.value = 'basic'
    ElMessage.warning(t('validation.required'))
    return
  }
  if (!columns.value.length) {
    section.value = 'columns'
    ElMessage.warning(label('empty_columns'))
    return
  }
  const result = buildFilters(props.schema, filters.value)
  if (result.filters.length !== filters.value.length) {
    errors.value = result.errors.map((issue) =>
      issue ? t(issue.messageKey, issue.args ?? {}) : '',
    )
    section.value = 'filter'
    ElMessage.warning(label('incomplete'))
    return
  }
  emit('save', {
    ...initial,
    name: name.value.trim(),
    scope: personal ? 'personal' : 'public',
    columns: columns.value,
    filters: result.filters,
    sort: sort.value,
    settings: {
      audienceUserIds: personal ? null : (audience.value ?? []),
      isDefault: initial.settings?.isDefault ?? false,
      groupField: group.value || null,
      rowHeight: height.value,
      icon: icon.value,
      allowedFields: allowed.value,
    },
  })
}
</script>

<template>
  <el-drawer
    :model-value="true"
    append-to-body
    class="sf-view-editor"
    size="min(700px,100vw)"
    :title="label(initial.id || initial.settings?.isDefault ? 'edit' : 'create')"
    :close-on-click-modal="false"
    :close-on-press-escape="!saving"
    :show-close="!saving"
    @close="emit('close')"
  >
    <div class="editor">
      <nav>
        <button
          v-for="(component, key) in sections"
          :key="key"
          type="button"
          :data-section="key"
          :aria-pressed="section === key"
          @click="section = key"
        >
          <el-icon><component :is="component" /></el-icon>{{ label(key) }}
        </button>
      </nav>
      <section>
        <h3>{{ label(section) }}</h3>
        <el-form
          v-if="section === 'basic'"
          label-width="104px"
          label-position="left"
          @submit.prevent
        >
          <el-form-item required :label="label('name')"
            ><el-input v-model="name" maxlength="50"
          /></el-form-item>
          <el-form-item :label="label('icon')"
            ><button
              v-for="(color, index) in colors"
              :key="color"
              type="button"
              class="icon-choice"
              :style="{ color }"
              :aria-label="label('icon') + (index + 1)"
              :aria-pressed="icon === index"
              @click="icon = index"
            >
              <el-icon><Tickets /></el-icon></button
          ></el-form-item>
          <el-form-item :label="label('group')"
            ><el-select v-model="group" clearable :placeholder="label('none')" class="view-group"
              ><el-option
                v-for="field in groups"
                :key="field.key"
                :value="field.key"
                :label="titles.get(field.key)" /></el-select
          ></el-form-item>
          <el-form-item :label="t('ui.kernel.schema_table.action.row_height')"
            ><el-radio-group v-model="height"
              ><el-radio-button v-for="h in [32, 36, 44]" :key="h" :value="h">{{
                label('height_' + h)
              }}</el-radio-button></el-radio-group
            ></el-form-item
          >
          <el-form-item :label="label('range')">
            <SfViewAudience v-if="canPublish" v-model="audience" />
            <el-tag v-else type="info">{{ t('ui.kernel.schema_table.audience.self') }}</el-tag>
          </el-form-item>
        </el-form>
        <SfViewFields
          v-else-if="section === 'permissions' || section === 'columns'"
          v-model:allowed="allowed"
          v-model:columns="columns"
          :schema="schema"
          :titles="titles"
          :section="section"
        />
        <SfFilterPanel
          v-else-if="section === 'filter'"
          v-model="filters"
          compact
          :schema="schema"
          :errors="errors"
          @update:model-value="errors = []"
        />
        <SfSortConditions v-else v-model="sort" :fields="sortable" />
      </section>
    </div>
    <template #footer
      ><el-button :disabled="saving" @click="emit('close')">{{
        t('common.action.cancel')
      }}</el-button
      ><el-button type="primary" :loading="saving" data-action="save-view" @click="submit">{{
        t('common.action.confirm')
      }}</el-button></template
    >
  </el-drawer>
</template>

<style scoped src="./SfViewDrawer.css"></style>
