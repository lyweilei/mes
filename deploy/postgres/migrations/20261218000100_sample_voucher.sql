-- 样例模块（BE-408 空壳模块）的 sample schema 与 voucher 表。
-- 全新库的 schema 由 deploy/postgres/init 建；早于该模块创建的库没有它，这里补上（与 init 脚本对租户 schema 的授权一致）。
-- 可重复执行；RLS 与索引与 TenantMigrationsSqlGenerator 的产出一致。

CREATE SCHEMA IF NOT EXISTS sample AUTHORIZATION erp_owner;
GRANT USAGE ON SCHEMA sample TO erp_app, erp_platform, erp_readonly;
ALTER DEFAULT PRIVILEGES FOR ROLE erp_owner IN SCHEMA sample GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO erp_app;

CREATE TABLE IF NOT EXISTS sample.voucher (
    id uuid NOT NULL,
    tenant_id uuid NOT NULL,
    code text NOT NULL,
    title text NOT NULL,
    remark text,
    status text NOT NULL,
    ext jsonb NOT NULL DEFAULT '{}',
    created_at timestamp with time zone NOT NULL,
    created_by uuid NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    updated_by uuid NOT NULL,
    CONSTRAINT pk_voucher PRIMARY KEY (id)
);

CREATE INDEX IF NOT EXISTS gx_voucher_ext ON sample.voucher USING gin (ext);
CREATE UNIQUE INDEX IF NOT EXISTS ux_voucher_tenant_id_code ON sample.voucher (tenant_id, code);

ALTER TABLE sample.voucher ENABLE ROW LEVEL SECURITY;
ALTER TABLE sample.voucher FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON sample.voucher;
CREATE POLICY tenant_isolation ON sample.voucher
    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
