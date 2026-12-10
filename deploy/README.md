# 本地开发环境

对应 task.md BE-002。用 docker compose 启动后端依赖：PostgreSQL 16、Redis 7、RabbitMQ、MinIO、Jaeger。应用本身（`Platform.Host`、`Platform.Gateway`）在本机用 `dotnet run` 启动，便于调试。

## 前置

- Docker（含 `docker compose` v2）
- .NET SDK 10（版本见仓库根目录 `global.json`）

## 常用命令

```bash
./deploy/dev.sh up        # 启动并等待健康检查通过
./deploy/dev.sh status    # 查看状态
./deploy/dev.sh logs postgres
./deploy/dev.sh psql erp_app   # 以应用角色进入数据库，验证权限与 RLS
./deploy/dev.sh down      # 停止（保留数据）
./deploy/dev.sh reset     # 删除数据卷后重建（修改了数据库初始化脚本时用）
```

Windows 上没有 bash 时，可直接执行等价命令：`docker compose -f deploy/docker-compose.yml --env-file deploy/.env.example up -d --wait`。

## 端口与账号

密码均为**本地开发默认值**，仅用于本机。需要修改时复制 `.env.example` 为 `.env`（已被 git 忽略）。

| 服务 | 地址 | 账号 |
| --- | --- | --- |
| PostgreSQL | `localhost:5432`，数据库 `erp` | 见下表 |
| Redis | `localhost:6379` | 无密码 |
| RabbitMQ | `localhost:5672`；管理界面 http://localhost:15672 | `erp` / `erp_dev` |
| MinIO | `localhost:9000`；控制台 http://localhost:9001 | `erp` / `erp_minio_dev`，桶 `erp`（私有） |
| Jaeger | 界面 http://localhost:16686；OTLP gRPC `4317`、HTTP `4318` | — |

## 数据库角色与 schema

首次创建数据卷时由 `postgres/init/01-roles-and-schemas.sh` 初始化，对应 `docs/standards/06` §1、§7：

| 角色 | 默认密码 | 用途 | 权限 |
| --- | --- | --- | --- |
| `erp_owner` | `erp_owner_dev` | 执行迁移、表属主 | 拥有 `platform` / `kernel` / `basedata` schema；不被应用使用 |
| `erp_app` | `erp_app_dev` | 应用日常连接 | 租户 schema（`kernel`、`basedata`）的增删改查；**非表属主、受 RLS 约束**；无权访问 `platform` |
| `erp_platform` | `erp_platform_dev` | `SystemDbContext`（登录链路、租户开通、跨租户统计） | 全部 schema 的增删改查；`BYPASSRLS` |
| `erp_readonly` | `erp_readonly_dev` | 运维排查 | 只读；受 RLS 约束 |

- 迁移以 `erp_owner` 执行后新建的表会自动按上表授权（`ALTER DEFAULT PRIVILEGES`），无需在迁移里写 `GRANT`
- `cap`、`hangfire` schema 归 `erp_app`，由框架启动时自建表
- **新增业务模块**：在初始化脚本中追加该模块的 schema 及 `erp_app` 默认授权，然后执行 `./deploy/dev.sh reset`

应用连接串在 `src/Platform.Host/appsettings.Development.json`。
