-- BE-408：部门 / 计量单位 / 物料分类 / 用户迁移到 RecordService 后的存量库表结构变更
-- 依据：docs/adr/0084、0087 §7。尚无迁移执行器，由运维以 erp_owner 在维护窗口手工执行一次：
--   psql -U erp_owner -d erp -v ON_ERROR_STOP=1 -f deploy/postgres/migrations/2026-12-be408-recordservice-schema.sql
-- 整个脚本在一个事务内，失败即回滚；执行前请停止宿主（旧代码读不到新列），不可重复执行。
-- 新建库（./deploy/dev.sh bootstrap 或 GenerateCreateScript）无需此脚本。
BEGIN;

-- 1. 部门：is_enabled → status；上级列 parent_department_id → parent_id；新增 ext
ALTER TABLE basedata.department ADD COLUMN status text;
UPDATE basedata.department SET status = CASE WHEN is_enabled THEN 'active' ELSE 'disabled' END;
ALTER TABLE basedata.department ALTER COLUMN status SET NOT NULL, DROP COLUMN is_enabled;
ALTER TABLE basedata.department RENAME COLUMN parent_department_id TO parent_id;
ALTER TABLE basedata.department ADD COLUMN ext jsonb NOT NULL DEFAULT '{}';
CREATE INDEX gx_department_ext ON basedata.department USING gin (ext);

-- 2. 计量单位：is_enabled → status；新增 ext
ALTER TABLE basedata.unit ADD COLUMN status text;
UPDATE basedata.unit SET status = CASE WHEN is_enabled THEN 'active' ELSE 'disabled' END;
ALTER TABLE basedata.unit ALTER COLUMN status SET NOT NULL, DROP COLUMN is_enabled;
ALTER TABLE basedata.unit ADD COLUMN ext jsonb NOT NULL DEFAULT '{}';
CREATE INDEX gx_unit_ext ON basedata.unit USING gin (ext);

-- 3. 物料分类：parent_category_id → parent_id（索引与外键同步改名）；新增 ext
ALTER TABLE basedata.material_category RENAME COLUMN parent_category_id TO parent_id;
ALTER INDEX basedata.ix_material_category_parent_category_id RENAME TO ix_material_category_parent_id;
ALTER TABLE basedata.material_category RENAME CONSTRAINT fk_material_category_parent_category_id TO fk_material_category_parent_id;
ALTER TABLE basedata.material_category ADD COLUMN ext jsonb NOT NULL DEFAULT '{}';
CREATE INDEX gx_material_category_ext ON basedata.material_category USING gin (ext);

-- 4. 用户：is_enabled → status；所属部门由关联表改为 uuid[] 列；新增 ext
ALTER TABLE basedata.app_user ADD COLUMN status text;
UPDATE basedata.app_user SET status = CASE WHEN is_enabled THEN 'active' ELSE 'disabled' END;
ALTER TABLE basedata.app_user ALTER COLUMN status SET NOT NULL, DROP COLUMN is_enabled;
ALTER TABLE basedata.app_user ADD COLUMN department_ids uuid[] NOT NULL DEFAULT ARRAY[]::uuid[], ADD COLUMN ext jsonb NOT NULL DEFAULT '{}';
UPDATE basedata.app_user u SET department_ids = COALESCE((SELECT array_agg(d.department_id ORDER BY d.department_id) FROM basedata.app_user_department d WHERE d.user_id = u.id), ARRAY[]::uuid[]);
DROP TABLE basedata.app_user_department;
CREATE INDEX gx_app_user_ext ON basedata.app_user USING gin (ext);
CREATE INDEX gx_app_user_department_ids ON basedata.app_user USING gin (department_ids);

COMMIT;
