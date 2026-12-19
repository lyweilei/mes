-- 物料默认工艺路线（PRD F-B03，QA-204 补做）：basedata.material 新增 default_routing_id（可空），引用 basedata.routing。
-- 同一 schema 内的外键，RESTRICT：被物料作默认路线的工艺路线不能被物理删除。可重复执行。

ALTER TABLE basedata.material ADD COLUMN IF NOT EXISTS default_routing_id uuid;

CREATE INDEX IF NOT EXISTS ix_material_default_routing_id ON basedata.material (default_routing_id);

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'fk_material_default_routing_id' AND conrelid = 'basedata.material'::regclass) THEN
        ALTER TABLE basedata.material
            ADD CONSTRAINT fk_material_default_routing_id FOREIGN KEY (default_routing_id)
            REFERENCES basedata.routing (id) ON DELETE RESTRICT;
    END IF;
END $$;
