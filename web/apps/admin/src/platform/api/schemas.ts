import type { FormMode, FormSchema, ListSchema } from '@mes/shared'

import type { ApiClients } from './api-clients'

/*
 * 取表单 / 列表 Schema（BE-009 / BE-010）。生成的客户端类型与 `@mes/shared` 的契约类型同源于后端 C# 契约，
 * 唯一差别是契约把 formula.resultType 收窄为可作结果的类型（契约 §3.4），后端类型写的是全部字段类型；
 * 收窄只在这里做一次，运行时由渲染器在开发环境下的 checkFormSchema / checkListSchema 把关。
 */

export async function fetchFormSchema(
  api: ApiClients,
  objectCode: string,
  mode: FormMode,
): Promise<FormSchema> {
  return (await api.kernel.getFormSchema(objectCode, mode)) as FormSchema
}

export async function fetchListSchema(api: ApiClients, objectCode: string): Promise<ListSchema> {
  return (await api.kernel.getListSchema(objectCode)) as ListSchema
}
