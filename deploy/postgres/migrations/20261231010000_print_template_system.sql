-- 打印模板新增「系统模板」标记（ADR 0098）：模块预置的模板不可编辑、不可删除，只能复制。已有模板保持非系统模板。
ALTER TABLE kernel.print_template ADD COLUMN IF NOT EXISTS is_system boolean NOT NULL DEFAULT false;
