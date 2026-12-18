#!/bin/sh
# 首次创建数据卷时由 postgres 镜像自动执行（/docker-entrypoint-initdb.d）。
# 建立数据库角色与 schema，对应 docs/standards/06 §1、§7：
#   erp_owner    迁移执行、表属主；不被应用使用
#   erp_app      应用日常连接；租户 schema 的 DML；非表属主；受 RLS 约束
#   erp_platform SystemDbContext（登录链路、租户开通、跨租户统计）；BYPASSRLS
#   erp_readonly 运维排查；只读；受 RLS 约束
# 修改本脚本后需执行 ./deploy/dev.sh reset 重建数据卷才会生效。
set -eu

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
  -v erp_db="$ERP_DB" \
  -v owner_password="$ERP_OWNER_PASSWORD" \
  -v app_password="$ERP_APP_PASSWORD" \
  -v platform_password="$ERP_PLATFORM_PASSWORD" \
  -v readonly_password="$ERP_READONLY_PASSWORD" <<'SQL'
CREATE ROLE erp_owner    LOGIN NOSUPERUSER NOCREATEROLE NOBYPASSRLS PASSWORD :'owner_password';
CREATE ROLE erp_app      LOGIN NOSUPERUSER NOCREATEROLE NOBYPASSRLS PASSWORD :'app_password';
CREATE ROLE erp_platform LOGIN NOSUPERUSER NOCREATEROLE BYPASSRLS   PASSWORD :'platform_password';
CREATE ROLE erp_readonly LOGIN NOSUPERUSER NOCREATEROLE NOBYPASSRLS PASSWORD :'readonly_password';

CREATE DATABASE :"erp_db" OWNER erp_owner ENCODING 'UTF8' TEMPLATE template0;
REVOKE ALL ON DATABASE :"erp_db" FROM PUBLIC;
GRANT CONNECT, TEMPORARY ON DATABASE :"erp_db" TO erp_app, erp_platform, erp_readonly;
SQL

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$ERP_DB" <<'SQL'
REVOKE ALL ON SCHEMA public FROM PUBLIC;

-- 平台层：不启用 RLS；只有 erp_platform（SystemDbContext）读写
CREATE SCHEMA platform AUTHORIZATION erp_owner;
GRANT USAGE ON SCHEMA platform TO erp_platform, erp_readonly;

-- 租户数据 schema：内核 + 业务模块。新增业务模块时在此追加一行
CREATE SCHEMA kernel   AUTHORIZATION erp_owner;
CREATE SCHEMA basedata AUTHORIZATION erp_owner;
CREATE SCHEMA sample   AUTHORIZATION erp_owner;
GRANT USAGE ON SCHEMA kernel, basedata, sample TO erp_app, erp_platform, erp_readonly;

-- 迁移（erp_owner）以后新建的对象自动授权，应用角色永远不是表属主
ALTER DEFAULT PRIVILEGES FOR ROLE erp_owner
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO erp_platform;
ALTER DEFAULT PRIVILEGES FOR ROLE erp_owner
  GRANT SELECT ON TABLES TO erp_readonly;
ALTER DEFAULT PRIVILEGES FOR ROLE erp_owner
  GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO erp_app, erp_platform;
ALTER DEFAULT PRIVILEGES FOR ROLE erp_owner
  GRANT EXECUTE ON FUNCTIONS TO erp_app, erp_platform;

-- erp_app 只获得租户 schema 的表权限，拿不到 platform 下的表。新增业务模块时在此追加
ALTER DEFAULT PRIVILEGES FOR ROLE erp_owner IN SCHEMA kernel, basedata, sample
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO erp_app;

-- 框架自带表（CAP 本地消息表、Hangfire）：由框架在启动时自建，归 erp_app 所有
CREATE SCHEMA cap      AUTHORIZATION erp_app;
CREATE SCHEMA hangfire AUTHORIZATION erp_app;
GRANT USAGE ON SCHEMA cap, hangfire TO erp_readonly;
SQL
