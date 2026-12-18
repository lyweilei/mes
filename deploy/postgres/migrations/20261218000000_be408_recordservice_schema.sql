-- BE-408：部门 / 计量单位 / 物料分类 / 用户迁移到 RecordService 后的表结构变更（ADR 0084、0087 §7）。
-- 由迁移执行器（tools/Mes.Migrate，ADR 0088）在一个事务内执行；不写 BEGIN / COMMIT。
-- 写成可重复执行：以列是否存在判断，已是新结构的库（如全新建库）直接跳过。
-- 表属主 erp_owner 也受 FORCE ROW LEVEL SECURITY 约束（无租户变量时看不到任何行），
-- 因此回填数据的表先 NO FORCE，脚本末尾恢复 FORCE（同一事务内，对外不可见）。

ALTER TABLE basedata.department NO FORCE ROW LEVEL SECURITY;
ALTER TABLE basedata.unit NO FORCE ROW LEVEL SECURITY;
ALTER TABLE basedata.app_user NO FORCE ROW LEVEL SECURITY;
ALTER TABLE IF EXISTS basedata.app_user_department NO FORCE ROW LEVEL SECURITY;

DO $$
BEGIN
    -- 1. 部门：is_enabled → status；上级列 parent_department_id → parent_id；新增 ext
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'basedata' AND table_name = 'department' AND column_name = 'is_enabled') THEN
        ALTER TABLE basedata.department ADD COLUMN status text;
        UPDATE basedata.department SET status = CASE WHEN is_enabled THEN 'active' ELSE 'disabled' END;
        ALTER TABLE basedata.department ALTER COLUMN status SET NOT NULL, DROP COLUMN is_enabled;
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'basedata' AND table_name = 'department' AND column_name = 'parent_department_id') THEN
        ALTER TABLE basedata.department RENAME COLUMN parent_department_id TO parent_id;
    END IF;
    ALTER TABLE basedata.department ADD COLUMN IF NOT EXISTS ext jsonb NOT NULL DEFAULT '{}';
    CREATE INDEX IF NOT EXISTS gx_department_ext ON basedata.department USING gin (ext);

    -- 2. 计量单位：is_enabled → status；新增 ext
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'basedata' AND table_name = 'unit' AND column_name = 'is_enabled') THEN
        ALTER TABLE basedata.unit ADD COLUMN status text;
        UPDATE basedata.unit SET status = CASE WHEN is_enabled THEN 'active' ELSE 'disabled' END;
        ALTER TABLE basedata.unit ALTER COLUMN status SET NOT NULL, DROP COLUMN is_enabled;
    END IF;
    ALTER TABLE basedata.unit ADD COLUMN IF NOT EXISTS ext jsonb NOT NULL DEFAULT '{}';
    CREATE INDEX IF NOT EXISTS gx_unit_ext ON basedata.unit USING gin (ext);

    -- 3. 物料分类：parent_category_id → parent_id（索引与外键同步改名）；新增 ext
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'basedata' AND table_name = 'material_category' AND column_name = 'parent_category_id') THEN
        ALTER TABLE basedata.material_category RENAME COLUMN parent_category_id TO parent_id;
        ALTER INDEX basedata.ix_material_category_parent_category_id RENAME TO ix_material_category_parent_id;
        ALTER TABLE basedata.material_category RENAME CONSTRAINT fk_material_category_parent_category_id TO fk_material_category_parent_id;
    END IF;
    ALTER TABLE basedata.material_category ADD COLUMN IF NOT EXISTS ext jsonb NOT NULL DEFAULT '{}';
    CREATE INDEX IF NOT EXISTS gx_material_category_ext ON basedata.material_category USING gin (ext);

    -- 4. 用户：is_enabled → status；所属部门由关联表改为 uuid[] 列；新增 ext
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'basedata' AND table_name = 'app_user' AND column_name = 'is_enabled') THEN
        ALTER TABLE basedata.app_user ADD COLUMN status text;
        UPDATE basedata.app_user SET status = CASE WHEN is_enabled THEN 'active' ELSE 'disabled' END;
        ALTER TABLE basedata.app_user ALTER COLUMN status SET NOT NULL, DROP COLUMN is_enabled;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'basedata' AND table_name = 'app_user' AND column_name = 'department_ids') THEN
        ALTER TABLE basedata.app_user ADD COLUMN department_ids uuid[] NOT NULL DEFAULT ARRAY[]::uuid[];
        IF to_regclass('basedata.app_user_department') IS NOT NULL THEN
            UPDATE basedata.app_user u SET department_ids = COALESCE(
                (SELECT array_agg(d.department_id ORDER BY d.department_id) FROM basedata.app_user_department d WHERE d.user_id = u.id), ARRAY[]::uuid[]);
        END IF;
    END IF;
    ALTER TABLE basedata.app_user ADD COLUMN IF NOT EXISTS ext jsonb NOT NULL DEFAULT '{}';
    DROP TABLE IF EXISTS basedata.app_user_department;
    CREATE INDEX IF NOT EXISTS gx_app_user_ext ON basedata.app_user USING gin (ext);
    CREATE INDEX IF NOT EXISTS gx_app_user_department_ids ON basedata.app_user USING gin (department_ids);
END
$$;

ALTER TABLE basedata.department FORCE ROW LEVEL SECURITY;
ALTER TABLE basedata.unit FORCE ROW LEVEL SECURITY;
ALTER TABLE basedata.app_user FORCE ROW LEVEL SECURITY;
