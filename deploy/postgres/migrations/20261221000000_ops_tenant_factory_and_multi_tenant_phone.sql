-- 开通租户：工厂代码 / 工厂名称（必填）与营业执照（可选）；同一手机号可绑定不同租户。可重复执行。
ALTER TABLE platform.tenant ADD COLUMN IF NOT EXISTS factory_code varchar(32);
ALTER TABLE platform.tenant ADD COLUMN IF NOT EXISTS factory_name varchar(100);
ALTER TABLE platform.tenant ADD COLUMN IF NOT EXISTS business_license_key varchar(300);
ALTER TABLE platform.tenant ADD COLUMN IF NOT EXISTS business_license_name varchar(200);

-- 已有租户补一个确定的工厂代码（T + 租户 ID 后 12 位十六进制；UUID v7 的前 12 位只是毫秒时间戳，同毫秒创建会撞，后段是随机位）与工厂名称（沿用企业名称），运营可日后再改
UPDATE platform.tenant SET factory_code = 'T' || upper(substr(replace(id::text, '-', ''), 21, 12)) WHERE factory_code IS NULL;
UPDATE platform.tenant SET factory_name = name WHERE factory_name IS NULL;
ALTER TABLE platform.tenant ALTER COLUMN factory_code SET NOT NULL;
ALTER TABLE platform.tenant ALTER COLUMN factory_name SET NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_tenant_factory_code ON platform.tenant (factory_code);

-- 登录账号：手机号由全平台唯一改为租户内唯一
DROP INDEX IF EXISTS platform.ux_tenant_user_account_phone;
CREATE UNIQUE INDEX IF NOT EXISTS ux_tenant_user_account_tenant_id_phone ON platform.tenant_user_account (tenant_id, phone);
CREATE INDEX IF NOT EXISTS ix_tenant_user_account_phone ON platform.tenant_user_account (phone);
