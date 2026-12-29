import type { ListView } from '@mes/shared'

import type { ApiClients } from '@/platform/api/api-clients'
import type { SavedView, TableViews, ViewSnapshot } from '@/platform/schema-table/types'

import type { ListViewDto, SaveListViewRequest } from '@mes/api-client'

/** 生成的客户端把契约里的 `fixed` 声明成了宽松对象类型，此处按契约收窄 */
const toView = (dto: ListViewDto): SavedView => dto as unknown as SavedView

function body(
  snapshot: ViewSnapshot,
): Pick<SaveListViewRequest, 'columns' | 'filters' | 'sort' | 'settings'> {
  return {
    settings: snapshot.settings,
    columns: snapshot.columns as SaveListViewRequest['columns'],
    filters: snapshot.filters as SaveListViewRequest['filters'],
    sort: snapshot.sort,
  }
}

/** 某个业务对象列表的视图接口（`/api/kernel/list-views/{objectCode}`，BE-112）接到 Schema 表格 */
export function listViewSource(api: ApiClients, objectCode: string): TableViews {
  return {
    list: async () => (await api.kernel.listListViews(objectCode)).map(toView),
    create: async (name: string, scope: ListView['scope'], snapshot: ViewSnapshot) =>
      toView(await api.kernel.createListView(objectCode, { name, scope, ...body(snapshot) })),
    overwrite: async (view: SavedView, snapshot: ViewSnapshot) =>
      toView(
        await api.kernel.updateListView(objectCode, view.id, {
          name: view.name,
          scope: view.scope,
          version: view.version,
          ...body(snapshot),
        }),
      ),
    remove: (view: SavedView) => api.kernel.deleteListView(objectCode, view.id),
  }
}
