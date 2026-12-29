-- 旧视图保留原来的列、筛选与排序，未设置时使用列表默认展示方式。
ALTER TABLE kernel.list_view ADD COLUMN IF NOT EXISTS settings jsonb;
