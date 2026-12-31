-- 自定义字段类型新增 money（金额）与 image（图片）（契约 1.4，ADR 0098）：放宽 kernel.field_definition 的类型检查约束。
-- 可重复执行（先删后建同名约束）。
ALTER TABLE kernel.field_definition DROP CONSTRAINT IF EXISTS ck_field_definition_type;
ALTER TABLE kernel.field_definition ADD CONSTRAINT ck_field_definition_type CHECK (type IN (
    'text', 'textarea', 'integer', 'decimal', 'date', 'datetime', 'select', 'multi_select', 'switch',
    'reference', 'multi_reference', 'attachment', 'formula', 'money', 'image'));
