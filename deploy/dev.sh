#!/usr/bin/env bash
# 本地开发环境一键脚本（BE-002）。用法见 deploy/README.md。
set -euo pipefail

cd "$(dirname "$0")"

compose() {
  docker compose --env-file "$(env_file)" -f docker-compose.yml "$@"
}

env_file() {
  if [[ -f .env ]]; then echo .env; else echo .env.example; fi
}

usage() {
  cat <<'EOF'
用法：./deploy/dev.sh <命令>

  up         启动全部依赖并等待健康检查通过
  down       停止并移除容器（保留数据）
  reset      停止并删除全部数据卷后重新启动（数据库初始化脚本会重新执行）
  status     查看容器状态
  logs       跟踪日志，可附服务名：./deploy/dev.sh logs postgres
  psql       以指定角色进入数据库，默认 erp_app：./deploy/dev.sh psql erp_owner
  migrate    执行待执行的数据库迁移（erp_owner，deploy/postgres/migrations）
  bootstrap  初始化开发库：建表并登记开发账号（幂等），可附 --phone <手机号> / --tenant-id <UUID>
EOF
}

print_endpoints() {
  cat <<'EOF'

本地依赖已就绪：
  PostgreSQL  localhost:5432   数据库 erp（角色 erp_owner / erp_app / erp_platform / erp_readonly）
  Redis       localhost:6379
  RabbitMQ    localhost:5672   管理界面 http://localhost:15672  （erp / erp_dev）
  MinIO       localhost:9000   控制台   http://localhost:9001   （erp / erp_minio_dev，桶 erp）
  Jaeger      http://localhost:16686   OTLP gRPC localhost:4317 / HTTP localhost:4318

新数据卷还没有表：执行 ./deploy/dev.sh bootstrap 建表并登记开发账号。
EOF
}

command="${1:-}"
shift || true

case "$command" in
  up)
    compose up -d --wait
    print_endpoints
    ;;
  down)
    compose down
    ;;
  reset)
    compose down --volumes
    compose up -d --wait
    print_endpoints
    ;;
  status)
    compose ps
    ;;
  logs)
    compose logs -f "$@"
    ;;
  psql)
    role="${1:-erp_app}"
    case "$role" in
      erp_owner|erp_app|erp_platform|erp_readonly|postgres) ;;
      *) echo "未知角色：$role" >&2; exit 1 ;;
    esac
    # 容器内经 Unix socket 连接（镜像默认 trust），以该角色身份登录，便于验证权限与 RLS
    compose exec postgres sh -c "exec psql -U $role -d \"\$ERP_DB\""
    ;;
  migrate)
    # 迁移执行器（ADR 0088）：连接串缺省为开发库的 erp_owner，可用 ConnectionStrings__Migrations 覆盖
    export ConnectionStrings__Migrations="${ConnectionStrings__Migrations:-Host=localhost;Port=5432;Database=erp;Username=erp_owner;Password=erp_owner_dev}"
    dotnet run --project ../tools/Mes.Migrate -- "$@"
    ;;
  bootstrap)
    # 仅开发用（ADR 0023）：以 erp_owner 为宿主的全部 DbContext 建表，并登记开发账号
    dotnet run --project ../tools/Mes.DevBootstrap -- "$@"
    ;;
  *)
    usage
    [[ -z "$command" ]] && exit 0 || exit 1
    ;;
esac
