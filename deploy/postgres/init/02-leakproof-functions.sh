#!/bin/sh
# 首次创建数据卷时由 postgres 镜像自动执行（/docker-entrypoint-initdb.d），在 01 之后。
# 把经过安全评审的内置函数标为 LEAKPROOF，使租户表在 RLS 下也能用上相应的索引（ADR 0022）。
#
# - 只作用于业务库（pg_proc 按库存放），需要超级用户；可重复执行
# - pg_dump / pg_restore、pg_upgrade 都不会带上这一标记（它改的是系统目录）：大版本升级、
#   逻辑备份恢复到新集群后必须再执行一次本脚本中的语句。缺失时只会变慢（退回全租户扫描），不影响隔离
# - 名单之外的函数一律不得标为 LEAKPROOF；新增须先做安全评审、记录 ADR，并同步 tests/TenantIsolation.Tests
#   的审计用例 RlsAuditTests.LeakproofFunctions_AreOnlyTheReviewedOnes
set -eu

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$ERP_DB" <<'SQL'
-- jsonb @> jsonb：自定义字段（ext）的「等于 / 在列表中 / 多选含有」筛选，走 GIN 索引 gx_<表>_ext
ALTER FUNCTION pg_catalog.jsonb_contains(jsonb, jsonb) LEAKPROOF;
SQL
