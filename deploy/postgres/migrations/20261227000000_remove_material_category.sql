-- 移除物料分类（ADR 0097）：物料不再有分类，物料分类对象、接口、权限一并删除。可重复执行。
-- 注意：会删除 basedata.material_category 表及 basedata.material.category_id 列中的全部数据，不可恢复。

-- 1. 物料：去掉分类外键、索引与列
ALTER TABLE basedata.material DROP CONSTRAINT IF EXISTS fk_material_category_id;
DROP INDEX IF EXISTS basedata.ix_material_category_id;
ALTER TABLE basedata.material DROP COLUMN IF EXISTS category_id;

-- 2. 物料分类表（自带的上级外键、索引、行级安全策略随表一并删除）
DROP TABLE IF EXISTS basedata.material_category;

-- 3. 内核里按对象代码 / 权限码保存的配置：物料分类本身的全部清掉；物料的编码规则若含分类段则恢复默认（手工），
--    物料的分类字段权限规则一并清掉
DELETE FROM kernel.numbering_counter WHERE object_code = 'basedata.material_category';
DELETE FROM kernel.numbering_rule WHERE object_code = 'basedata.material_category';
DELETE FROM kernel.numbering_rule
WHERE object_code = 'basedata.material'
  AND EXISTS (SELECT 1 FROM jsonb_array_elements(segments) AS segment WHERE segment ->> 'kind' = 'category');
DELETE FROM kernel.print_template WHERE object_code = 'basedata.material_category';
DELETE FROM kernel.role_data_scope WHERE object_code = 'basedata.material_category';
DELETE FROM kernel.role_field_rule WHERE object_code = 'basedata.material_category';
DELETE FROM kernel.role_field_rule WHERE object_code = 'basedata.material' AND field_key = 'categoryId';
DELETE FROM kernel.role_permission WHERE permission_code LIKE 'basedata.material\_category.%';
