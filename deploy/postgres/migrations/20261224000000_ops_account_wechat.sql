-- 运营账号支持微信扫码登录：绑定的微信 openid（ADR 0095 补充）
ALTER TABLE platform.ops_account ADD COLUMN IF NOT EXISTS wechat_open_id varchar(64);
CREATE UNIQUE INDEX IF NOT EXISTS ux_ops_account_wechat_open_id ON platform.ops_account (wechat_open_id) WHERE wechat_open_id IS NOT NULL;
