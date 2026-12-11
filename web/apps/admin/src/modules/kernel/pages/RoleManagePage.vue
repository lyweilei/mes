<script setup lang="ts">
// 角色与权限配置（FE-104，F-K07）：角色列表（预置角色只读、可复制）、基本信息、功能权限树、
// 数据范围、字段权限、成员分配。权限变更下一个请求即生效（ADR 0028 #2）。状态与动作见 useRoleEditor。
import { useI18n } from 'vue-i18n'

import RoleDataScopes from '../components/RoleDataScopes.vue'
import RoleFieldRules from '../components/RoleFieldRules.vue'
import RoleFunctionPermissions from '../components/RoleFunctionPermissions.vue'
import RoleMembers from '../components/RoleMembers.vue'
import { useRoleEditor } from '../components/useRoleEditor'

const MAX_NAME = 50

const { t } = useI18n()
const {
  roles,
  catalog,
  selectedId,
  preset,
  draft,
  tab,
  loading,
  failed,
  saving,
  savingMembers,
  errors,
  roleName,
  load,
  select,
  startCreate,
  save,
  saveMembers,
  copy,
  remove,
} = useRoleEditor()
</script>

<template>
  <el-card :header="t('ui.kernel.role.title')">
    <el-result v-if="failed" icon="error" :title="t('ui.kernel.role.load_failed')">
      <template #extra>
        <el-button type="primary" @click="load()">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <div v-else v-loading="loading" class="role-page">
      <div class="role-page__side">
        <el-button v-permission="'kernel.role.manage'" type="primary" @click="startCreate">
          {{ t('ui.kernel.role.create') }}
        </el-button>
        <el-menu class="role-page__list" :default-active="selectedId ?? ''">
          <el-menu-item v-for="r in roles" :key="r.id" :index="r.id" @click="select(r.id)">
            <span>{{ roleName(r) }}</span>
            <el-tag v-if="r.isPreset" size="small" type="info" class="role-page__tag">
              {{ t('ui.kernel.role.preset') }}
            </el-tag>
            <span class="role-page__count">{{ r.userCount }}</span>
          </el-menu-item>
        </el-menu>
      </div>
      <div class="role-page__main">
        <el-alert
          v-if="preset"
          type="info"
          :closable="false"
          :title="t('ui.kernel.role.preset_hint')"
          class="role-page__alert"
        />
        <div class="role-page__toolbar">
          <el-button v-if="preset && selectedId" v-permission="'kernel.role.manage'" @click="copy">
            {{ t('ui.kernel.role.copy') }}
          </el-button>
          <el-button
            v-if="!preset && selectedId"
            v-permission="'kernel.role.manage'"
            type="danger"
            plain
            @click="remove"
          >
            {{ t('common.action.delete') }}
          </el-button>
          <el-button
            v-if="!preset"
            v-permission="'kernel.role.manage'"
            type="primary"
            :loading="saving"
            @click="save"
          >
            {{ t('common.action.save') }}
          </el-button>
        </div>
        <el-tabs v-model="tab">
          <el-tab-pane :label="t('ui.kernel.role.tab.basic')" name="basic">
            <el-form label-width="100px" @submit.prevent>
              <el-form-item :label="t('ui.kernel.role.name')" :error="errors.get('name')" required>
                <el-input v-model="draft.name" :disabled="preset" :maxlength="MAX_NAME" />
              </el-form-item>
              <el-form-item :label="t('ui.kernel.role.description')">
                <el-input v-model="draft.description" type="textarea" :disabled="preset" />
              </el-form-item>
            </el-form>
          </el-tab-pane>
          <el-tab-pane :label="t('ui.kernel.role.tab.functions')" name="functions">
            <RoleFunctionPermissions
              v-model="draft.permissions"
              :items="catalog.items"
              :disabled="preset"
            />
          </el-tab-pane>
          <el-tab-pane :label="t('ui.kernel.role.tab.data_scope')" name="data_scope">
            <RoleDataScopes
              v-model:default-scope="draft.defaultScope"
              v-model:overrides="draft.scopeOverrides"
              :object-codes="catalog.objectCodes"
              :disabled="preset"
            />
          </el-tab-pane>
          <el-tab-pane :label="t('ui.kernel.role.tab.fields')" name="fields">
            <RoleFieldRules
              v-model="draft.fieldRules"
              :object-codes="catalog.objectCodes"
              :disabled="preset"
            />
          </el-tab-pane>
          <el-tab-pane v-if="selectedId" :label="t('ui.kernel.role.tab.members')" name="members">
            <RoleMembers
              v-model="draft.userIds"
              :disabled="preset"
              :saving="savingMembers"
              @save="saveMembers"
            />
          </el-tab-pane>
        </el-tabs>
      </div>
    </div>
  </el-card>
</template>

<style scoped>
.role-page {
  display: flex;
  gap: var(--el-spacing-lg, 24px);
  min-height: 320px;
}

.role-page__side {
  flex: none;
  width: 240px;
}

.role-page__list {
  margin-top: var(--el-spacing-sm, 8px);
}

.role-page__main {
  flex: 1;
  min-width: 0;
}

.role-page__tag {
  margin-left: var(--el-spacing-sm, 8px);
}

.role-page__count {
  margin-left: auto;
  color: var(--el-text-color-secondary);
}

.role-page__alert {
  margin-bottom: var(--el-spacing-sm, 8px);
}

.role-page__toolbar {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  justify-content: flex-end;
  margin-bottom: var(--el-spacing-sm, 8px);
}
</style>
