<script setup lang="ts">
import { ArrowDown, ArrowRight, Search } from '@element-plus/icons-vue'
import type { DepartmentDto } from '@mes/api-client'
import { computed, ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { useUserNames } from '@/platform/audit/useUserNames'
import { useShellStore } from '@/platform/layout/shell.store'
import { usePermissionStore } from '@/platform/permission/permission.store'

type Member = { id: string; name: string; departments: string[] }
// null 表示所有人，空数组表示还未选择，提交时须拦截。
const selected = defineModel<string[] | null>({ required: true })
const api = useApi().basedata
const permissions = usePermissionStore()
const me = useShellStore().user?.userId
const { names, resolve } = useUserNames()
const { t } = useI18n()
const text = (key: string) => t('ui.kernel.schema_table.audience.' + key)
const root = ref<HTMLElement>()
const width = ref(420)
const open = ref(false)
const loading = ref(false)
const keyword = ref('')
const expanded = ref<string[]>([])
const users = shallowRef<Member[]>([])
const departments = shallowRef<DepartmentDto[]>([])
const query = computed(() => keyword.value.trim().toLowerCase())
const matches = (value: string) => value.toLowerCase().includes(query.value)
const display = (id: string) => names.get(id) || t('ui.kernel.audit.unknown_user')
watch(
  () => selected.value,
  (ids) => void resolve([me, ...(ids ?? [])]),
  { immediate: true },
)

let loaded = false
watch(open, (visible) => {
  if (visible) void load()
  else keyword.value = ''
})
async function load() {
  width.value = root.value?.offsetWidth || 420
  if (loaded || loading.value) return
  loading.value = true
  try {
    const grouped =
      permissions.can('basedata.user.view') && permissions.can('basedata.department.view')
    const list: Member[] = []
    if (grouped) departments.value = (await api.listDepartments()).items
    for (let page = 1; ; page++) {
      const result = grouped
        ? await api.queryUsers({ page, pageSize: 100, filters: [] })
        : await api.lookupUsers(undefined, page, 100)
      for (const row of result.items) {
        if ('values' in row) {
          const data = row.values as {
            name?: string
            account?: string
            departmentIds?: string[]
            status?: string
          }
          if (data.status === 'disabled') continue
          list.push({
            id: row.id,
            name: data.name || data.account || display(row.id),
            departments: data.departmentIds ?? [],
          })
        } else list.push({ id: row.id, name: row.label, departments: [] })
      }
      if (!result.items.length || page * result.pageSize >= result.total) break
    }
    users.value = list
    for (const user of list) names.set(user.id, user.name)
    loaded = true
  } catch (error) {
    notifyError(error, t)
  } finally {
    loading.value = false
  }
}

const groups = computed(() => {
  const byId = new Map(departments.value.map((dep) => [dep.id, dep]))
  const buckets = new Map<string, Member[]>()
  for (const member of users.value) {
    const ids = new Set<string>()
    for (const id of member.departments) {
      let dep = byId.get(id)
      while (dep && !ids.has(dep.id)) {
        ids.add(dep.id)
        dep = dep.parentId ? byId.get(dep.parentId) : undefined
      }
    }
    if (!ids.size) ids.add('')
    for (const id of ids) {
      if (!buckets.has(id)) buckets.set(id, [])
      buckets.get(id)!.push(member)
    }
  }
  return [...buckets].flatMap(([id, people]) => {
    const name = byId.get(id)?.name ?? text('other')
    const members = matches(name) ? people : people.filter((person) => matches(person.name))
    return members.length ? [{ id, name, members, ids: members.map((m) => m.id) }] : []
  })
})
const flat = computed(() => !departments.value.length)
const allOpen = computed(() => groups.value.every((g) => expanded.value.includes(g.id)))
function toggle(ids: string[], checked: boolean) {
  const next = new Set(selected.value ?? [])
  for (const id of ids)
    if (checked) next.add(id)
    else next.delete(id)
  selected.value = [...next]
}
function count(ids: string[]) {
  return ids.filter((id) => selected.value?.includes(id)).length
}
function expand(id: string) {
  expanded.value = expanded.value.includes(id)
    ? expanded.value.filter((value) => value !== id)
    : [...expanded.value, id]
}
</script>

<template>
  <el-popover
    v-model:visible="open"
    placement="bottom-start"
    trigger="click"
    :width="width"
    :show-arrow="false"
    :offset="4"
    :popper-style="{ padding: '0', overflow: 'hidden' }"
  >
    <template #reference>
      <div
        ref="root"
        class="audience"
        role="combobox"
        tabindex="0"
        :aria-expanded="open"
        :aria-label="t('ui.kernel.schema_table.view.range')"
        @keydown.enter.prevent="open = !open"
        @keydown.esc="open = false"
      >
        <div class="tags">
          <el-tag v-if="selected === null" type="info" closable @close.stop="selected = []">{{
            text('all')
          }}</el-tag>
          <span v-else-if="!selected.length">{{ text('choose') }}</span>
          <el-tag
            v-for="id in selected ?? []"
            :key="id"
            type="info"
            closable
            @close.stop="toggle([id], false)"
            >{{ display(id) }}</el-tag
          >
        </div>
        <el-icon><ArrowDown /></el-icon>
      </div>
    </template>
    <div class="audience-list" @keydown.esc="open = false">
      <el-input v-model="keyword" :prefix-icon="Search" :placeholder="text('search')" clearable />
      <div class="scroll" v-loading="loading">
        <div class="heading">
          {{ text('mine')
          }}<button
            v-if="!flat"
            type="button"
            @click="expanded = allOpen ? [] : groups.map((g) => g.id)"
          >
            {{ text(allOpen ? 'collapse' : 'expand') }}
          </button>
        </div>
        <el-checkbox
          v-if="me && matches(display(me))"
          :model-value="!!selected?.includes(me)"
          @change="toggle([me!], Boolean($event))"
          >{{ display(me) }}</el-checkbox
        >
        <div class="heading">{{ t('ui.kernel.schema_table.view.all') }}</div>
        <el-checkbox
          class="everyone"
          :model-value="selected === null"
          @change="selected = $event ? null : []"
          >{{ text('all') }}</el-checkbox
        >
        <div v-for="group in groups" :key="group.id">
          <div v-if="!flat" class="department">
            <button
              type="button"
              :aria-label="group.name"
              :aria-expanded="!!query || expanded.includes(group.id)"
              @click="expand(group.id)"
            >
              <el-icon
                ><ArrowDown v-if="query || expanded.includes(group.id)" /><ArrowRight v-else
              /></el-icon>
            </button>
            <el-checkbox
              :model-value="count(group.ids) === group.ids.length"
              :indeterminate="count(group.ids) > 0 && count(group.ids) < group.ids.length"
              @change="toggle(group.ids, Boolean($event))"
              >{{ group.name
              }}<small>{{
                t('ui.kernel.schema_table.audience.count', { count: group.members.length })
              }}</small></el-checkbox
            >
          </div>
          <div v-if="flat || query || expanded.includes(group.id)" :class="{ members: !flat }">
            <el-checkbox
              v-for="member in group.members"
              :key="member.id"
              :data-member="member.id"
              :model-value="!!selected?.includes(member.id)"
              @change="toggle([member.id], Boolean($event))"
              >{{ member.name }}</el-checkbox
            >
          </div>
        </div>
      </div>
    </div>
  </el-popover>
</template>

<style scoped>
.audience,
.heading,
.department,
.tags {
  display: flex;
  align-items: center;
}
.audience,
.heading {
  justify-content: space-between;
}
.audience {
  width: 100%;
  min-height: 32px;
  box-sizing: border-box;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  padding: 3px 10px;
  cursor: pointer;
  color: var(--el-text-color-placeholder);
}
.audience[aria-expanded='true'] {
  border-color: var(--el-color-primary);
}
.tags {
  flex-wrap: wrap;
  gap: 4px;
  max-height: 88px;
  overflow: auto;
  line-height: 24px;
}
.scroll {
  max-height: min(300px, 40vh);
  overflow: auto;
}
.audience-list :deep(.el-input__wrapper) {
  box-shadow: none;
  height: 36px;
  padding: 0 14px;
}
.heading {
  background: var(--el-fill-color-light);
  padding: 0 16px;
  height: 32px;
  color: var(--el-text-color-secondary);
}
button {
  appearance: none;
  border: 0;
  background: transparent;
  padding: 0;
  cursor: pointer;
  font: inherit;
  color: var(--el-color-primary);
}
.department button {
  color: var(--el-text-color-regular);
  padding: 0 4px 0 14px;
  display: flex;
  height: 36px;
  align-items: center;
}
.audience-list .el-checkbox {
  display: flex;
  height: 36px;
  padding: 0 16px;
  margin: 0;
}
.department .el-checkbox {
  padding-left: 0;
  flex: 1;
}
.audience-list .el-checkbox:hover {
  background: var(--el-fill-color-lighter);
}
.audience-list :deep(.el-checkbox__label) {
  color: var(--el-text-color-regular);
}
.members {
  padding-left: 34px;
}
small {
  color: var(--el-text-color-secondary);
}
</style>
