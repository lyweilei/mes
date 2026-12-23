-- 登录方式扩展：手机号 + 密码、微信扫码绑定。可重复执行。
ALTER TABLE platform.tenant_user_account ADD COLUMN IF NOT EXISTS password_hash varchar(200);
ALTER TABLE platform.tenant_user_account ADD COLUMN IF NOT EXISTS password_failed_attempts integer NOT NULL DEFAULT 0;
ALTER TABLE platform.tenant_user_account ADD COLUMN IF NOT EXISTS password_locked_until timestamp with time zone;
ALTER TABLE platform.tenant_user_account ADD COLUMN IF NOT EXISTS wechat_open_id varchar(64);
CREATE UNIQUE INDEX IF NOT EXISTS ux_tenant_user_account_tenant_id_wechat_open_id ON platform.tenant_user_account (tenant_id, wechat_open_id) WHERE wechat_open_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_tenant_user_account_wechat_open_id ON platform.tenant_user_account (wechat_open_id) WHERE wechat_open_id IS NOT NULL;

ALTER TABLE platform.ops_account ADD COLUMN IF NOT EXISTS password_hash varchar(200);
ALTER TABLE platform.ops_account ADD COLUMN IF NOT EXISTS password_failed_attempts integer NOT NULL DEFAULT 0;
ALTER TABLE platform.ops_account ADD COLUMN IF NOT EXISTS password_locked_until timestamp with time zone;
