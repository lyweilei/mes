-- 自定义字段类型新增 multi_reference（多值引用，契约 1.3）：放宽 kernel.field_definition 的类型检查约束。
-- 可重复执行（先删后建同名约束）。
ALTER TABLE kernel.field_definition DROP CONSTRAINT IF EXISTS ck_field_definition_type;
ALTER TABLE kernel.field_definition ADD CONSTRAINT ck_field_definition_type CHECK (type IN (
    'text', 'textarea', 'integer', 'decimal', 'date', 'datetime', 'select', 'multi_select', 'switch',
    'reference', 'multi_reference', 'attachment', 'formula'));
