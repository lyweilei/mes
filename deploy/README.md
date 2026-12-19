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
./deploy/dev.sh bootstrap # 初始化开发库：建表 + 开发账号（见下文「初始化开发库」）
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

首次创建数据卷时由 `postgres/init/01-roles-and-schemas.sh` 初始化（随后执行 `02-leakproof-functions.sh`，见下文），对应 `docs/standards/06` §1、§7：

| 角色 | 默认密码 | 用途 | 权限 |
| --- | --- | --- | --- |
| `erp_owner` | `erp_owner_dev` | 执行迁移、表属主 | 拥有 `platform` / `kernel` / `basedata` / `sample` schema；不被应用使用 |
| `erp_app` | `erp_app_dev` | 应用日常连接 | 租户 schema（`kernel`、`basedata`、`sample`）的增删改查；**非表属主、受 RLS 约束**；无权访问 `platform` |
| `erp_platform` | `erp_platform_dev` | `SystemDbContext`（登录链路、租户开通、跨租户统计） | 全部 schema 的增删改查；`BYPASSRLS` |
| `erp_readonly` | `erp_readonly_dev` | 运维排查 | 只读；受 RLS 约束 |

- 迁移以 `erp_owner` 执行后新建的表会自动按上表授权（`ALTER DEFAULT PRIVILEGES`），无需在迁移里写 `GRANT`
- `cap`、`hangfire` schema 归 `erp_app`，由框架启动时自建表
- **新增业务模块**：在初始化脚本中追加该模块的 schema 及 `erp_app` 默认授权，然后执行 `./deploy/dev.sh reset`

### LEAKPROOF 函数（`postgres/init/02-leakproof-functions.sh`）

在业务库把经过安全评审的内置函数（目前只有 `jsonb_contains`，即 `jsonb @>`）标为 `LEAKPROOF`，使租户表在 RLS 下也能用 GIN 索引筛选自定义字段（决策与安全评审见 `docs/adr/0022`）。

- 需要超级用户；语句可重复执行
- **数据卷已存在时脚本不会自动执行**：`./deploy/dev.sh reset`，或以超级用户在业务库执行脚本中的 `ALTER FUNCTION` 语句
- **`pg_upgrade` 大版本升级、`pg_dump` 逻辑备份恢复到新集群后标记会丢失**（它改的是系统目录），必须重新执行；丢失只会让自定义字段筛选变慢，不影响租户隔离。核对：`SELECT proleakproof FROM pg_proc WHERE oid = 'pg_catalog.jsonb_contains(jsonb,jsonb)'::regprocedure`
- 名单之外的函数不得标为 LEAKPROOF：`tests/TenantIsolation.Tests` 的审计用例会失败

应用连接串在 `src/Platform.Host/appsettings.Development.json`。

## 数据库迁移

表结构变更以 SQL 脚本放在 `deploy/postgres/migrations/`，由迁移执行器自动执行（ADR 0088）：

```bash
./deploy/dev.sh migrate        # 执行待执行的迁移（erp_owner）
```

等价于 `ConnectionStrings__Migrations=<erp_owner 连接串> dotnet run --project tools/Mes.Migrate`；生产部署在发布新版本前运行同一命令。`bootstrap` 会自动处理：全新库把现有脚本记为已执行，已有库执行待执行的脚本。

## 初始化开发库

新建的数据卷只有 schema 与角色，**没有表**，也没有可登录的账号（租户开通 BE-402 未完成）。`up` 或 `reset` 之后执行一次：

```bash
./deploy/dev.sh bootstrap                        # 默认手机号 13800138000
./deploy/dev.sh bootstrap --phone 13900139000    # 再登记一个账号（同一开发租户下的另一个用户）
```

等价于 `dotnet run --project tools/Mes.DevBootstrap -- [--phone <手机号>] [--tenant-id <UUID>]`（Windows 无 bash 时用它）。它会：

1. 按宿主的开发环境配置装配服务（不启动、不监听端口），以 `erp_owner`（连接串 `ConnectionStrings:Migrations`）为每个 DbContext 建表：`platform`（OpenIddict、验证码、登录账号）、`kernel`、`basedata` 等，新增的模块自动纳入。RLS 与默认授权照常生效
2. 经登录账号登记服务登记开发账号：租户 `01930000-0000-7000-8000-000000000001`，用户 ID 由手机号确定（如 `01930000-0000-7000-8000-013800138000`）

可重复执行：已存在的表与账号会跳过。某个上下文的表只存在一部分（通常是模型改了），命令报错退出——执行 `./deploy/dev.sh reset` 后再 `bootstrap`。改了实体或表结构时同样要重建，迁移就绪后此命令改为执行迁移（决策见 `docs/adr/0023`）。

联调登录：依次启动宿主、网关与前端（`dotnet run --project src/Platform.Host`、`dotnet run --project src/Platform.Gateway`、在 `web/` 下 `pnpm dev`），在后台登录页输入上面的手机号，开发环境**不发短信，验证码打印在宿主日志**里（`验证码为 ……`）。同一手机号 60 秒内只能获取一次验证码。

仅用于本地开发：工具位于 `tools/`，不被宿主引用、不进入发布产物，环境固定为 `Development`。

## 生产部署的连接数

宿主有多个连接串（应用、平台、迁移等），Npgsql 每个连接串的连接池上限默认 100。PostgreSQL 默认 `max_connections=100`，请求排队时会出现 `53300 remaining connection slots are reserved`，接口直接返回 500（QA-403 在 300 人并发压测中复现，见 `docs/qa/QA-403-性能基线复测.md` 第 3 节）。生产部署时：

- 数据库 `max_connections` 要大于所有宿主实例各连接池上限之和，并留出运维与迁移的余量；
- 在连接串里显式设置 `Maximum Pool Size`，让多余的请求在池里排队而不是把数据库连接占满；
- 数据库前放连接池（如 PgBouncer）前需单独评估：租户变量只在事务内设置（`set_config(..., true)`），事务级池化在原理上兼容，但预处理语句等行为要实测。

压测用的 PostgreSQL 容器通过环境变量 `MES_PG_MAX_CONNECTIONS` 调大上限（只影响测试容器）。

## 网关与宿主

网关 `http://localhost:5000` 把 `/api/**`、`/ops-api/**` 转发到宿主 `http://localhost:5100`（BE-005，决策见 `docs/adr/0017`）。前端开发服务器的 `/api` 代理指向网关。

- **认证前置**：除登录接口（`POST /api/auth/sms-codes`、`/api/auth/token`、`/api/auth/revoke`）与 `/health` 外，网关拒绝没有有效访问令牌的请求（401）。网关从 `Gateway:Authentication:Issuer`（默认 `http://localhost:5100/`）的 `/.well-known/openid-configuration` 取签名公钥，因此**先启动宿主**；宿主重启后临时签名密钥会变，已签发的令牌全部失效，重新登录即可
- **限流**：配置节 `Gateway:RateLimiting`（按租户、按用户、未登录按 IP，固定窗口）；本地调试嫌碍事可设 `Gateway__RateLimiting__Enabled=false`
- **客户端 IP**：宿主只信任来自 `ForwardedHeaders:KnownProxies` / `KnownNetworks`（默认仅本机回环地址）的 `X-Forwarded-For`。部署时网关与宿主不在同一台机器，要把网关的地址或网段配进宿主
- 生产环境宿主多实例时配置 `Identity:Issuer` 为统一的内部地址，网关的 `Gateway:Authentication:Issuer` 配同一值
