#!/usr/bin/env bash
# 迁移脚本与模型一致性检查（ADR 0088 后续）：
#   A. 用「基线版本」（默认与当前提交的 merge-base）的代码建库 → 再用当前提交的迁移执行器升级
#   B. 用当前提交的代码全新建库
# 两库的结构（pg_dump -s，不含 cap / hangfire 框架自建表）必须一致；否则说明改了表结构却没有（或写错了）迁移脚本。
#
# 用法：deploy/ci/check-migrations.sh [<基线提交或分支>]   缺省 origin/main
# 需要：.NET SDK、psql / pg_dump、一个可用超级用户的 PostgreSQL（PGHOST / PGPORT / PGUSER / PGPASSWORD；缺省 localhost:5432 postgres）。
# 会 DROP 该服务器上的 erp 库与 erp_* 角色，只用于一次性的 CI 服务或本地测试库。
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
base_ref="${1:-origin/main}"
work="$(mktemp -d)"
trap 'git -C "$repo" worktree remove --force "$work/base" 2>/dev/null || true; rm -rf "$work"' EXIT

export PGHOST="${PGHOST:-localhost}" PGPORT="${PGPORT:-5432}" PGUSER="${PGUSER:-postgres}"
export POSTGRES_USER="$PGUSER" ERP_DB=erp
export ERP_OWNER_PASSWORD=owner_ci ERP_APP_PASSWORD=app_ci ERP_PLATFORM_PASSWORD=platform_ci ERP_READONLY_PASSWORD=readonly_ci
conn() { echo "Host=$PGHOST;Port=$PGPORT;Database=erp;Username=$1;Password=$2"; }
export ConnectionStrings__Migrations="$(conn erp_owner owner_ci)" ConnectionStrings__App="$(conn erp_app app_ci)" ConnectionStrings__Platform="$(conn erp_platform platform_ci)"

reset_database() {
  psql -v ON_ERROR_STOP=1 -q -d postgres \
    -c "DROP DATABASE IF EXISTS erp WITH (FORCE)" \
    -c "DROP ROLE IF EXISTS erp_owner" -c "DROP ROLE IF EXISTS erp_app" \
    -c "DROP ROLE IF EXISTS erp_platform" -c "DROP ROLE IF EXISTS erp_readonly" 2>/dev/null
  sh "$repo/deploy/postgres/init/01-roles-and-schemas.sh" >/dev/null
  sh "$repo/deploy/postgres/init/02-leakproof-functions.sh" >/dev/null
}

# 结构快照：去掉每次随机的 \restrict 行与行尾逗号（列顺序不同、末列位置不同都不算差异），排序后比较
snapshot() {
  pg_dump -d erp -s -x -O -N cap -N hangfire | grep -v '^\\\(un\)\?restrict' | sed 's/,$//' | grep -v '^$' | sort
}

base_commit="$(git -C "$repo" merge-base HEAD "$base_ref")"
echo "基线版本：$base_commit（$base_ref）"
git -C "$repo" worktree add -q --detach "$work/base" "$base_commit"

echo "== A. 基线版本建库 + 当前迁移执行器升级"
reset_database
# 在基线工作树里执行：DevBootstrap 从当前目录找仓库根并读取迁移脚本，不切目录会把本次新增的迁移也记为「已执行」
(cd "$work/base" && dotnet run --project tools/Mes.DevBootstrap -c Release >/dev/null)
dotnet run --project "$repo/tools/Mes.Migrate" -c Release --  --dir "$repo/deploy/postgres/migrations"
snapshot > "$work/migrated.sql"

echo "== B. 当前版本全新建库"
reset_database
dotnet run --project "$repo/tools/Mes.DevBootstrap" -c Release >/dev/null
snapshot > "$work/fresh.sql"

if diff -u "$work/migrated.sql" "$work/fresh.sql" > "$work/diff.txt"; then
  echo "一致：基线版本 + 迁移脚本 与 全新建库的表结构相同"
else
  cat "$work/diff.txt"
  echo "::error::表结构不一致（- 为「基线 + 迁移脚本」，+ 为「全新建库」）：改了实体 / 映射的表结构，需要在 deploy/postgres/migrations 新增迁移脚本，或脚本与模型不符"
  exit 1
fi
