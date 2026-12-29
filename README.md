# PbiGateway（自研 Power BI 本地网关）

把本机 Power BI Desktop 里打开的模型，变成一个带**登录、角色页面权限、行级数据权限、查询模板白名单、审计日志**的 HTTP 数据服务 + 看板托管平台。只依赖本机 Power BI Desktop，不需要任何第三方授权。

当前版本：`0.3.0-m3`

## 目录

```
PbiGateway/
├─ PbiGateway.csproj / Program.cs / Services.cs   # 源码（.NET 8 + ADOMD.NET 19.77.0）
├─ config.json                                     # 运行时配置（用户/角色/别名/授权/模板）
├─ www/                                            # 前端静态页
│  ├─ login.html / forbidden.html
│  └─ pages/ finance.html、sales.html、admin.html
├─ logs/audit.log                                  # 审计日志（JSONL）
└─ publish/                                        # 可直接分发的单文件版本
   ├─ PbiGateway.exe                               # 约 50MB 自包含单文件
   ├─ config.json
   ├─ www/
   └─ start-gateway.bat                            # 双击启动
```

## 快速开始

1. 用 Power BI Desktop 打开一个或多个 pbix（保持打开）。
2. 双击 `publish\start-gateway.bat`（或 `cd publish && PbiGateway.exe`）。
3. 浏览器打开 `http://127.0.0.1:5090/` 登录。

| 账号 | 密码 | 页面角色 | 数据授权 |
|---|---|---|---|
| `admin` | `Admin@2026` | 管理员 | 全部模型全部数据 |
| `finance` | `Fin@2026` | 财务看板 | 经营模型、预测模型（全部数据） |
| `sales` | `Sales@2026` | 销售看板 | 经营模型、预测模型（全部数据） |
| `east` | `East@2026` | 销售看板 | 经营模型 + 模型角色 `华东经理`（行级 RLS） |
| `viewer` | `Viewer@2026` | 只读角色（仅模板） | 经营模型，只能用预置查询模板；页面复用销售看板 |

> 首次部署请立刻在管理后台改掉默认密码。

## 权限模型

四层，全部在服务端强制：

1. **账号与会话**：PBKDF2-SHA256(100k) 口令哈希；登录后下发 `HttpOnly + SameSite=Lax` 的 `sid` Cookie；默认 8 小时过期；连续 5 次密码错误锁 30 秒；改密/删用户会踢掉该用户全部会话。
2. **页面权限（角色）**：`roles.<role>.pages` 控制能打开哪些页面；直接猜 URL 也会 403。
3. **数据权限（用户 × 模型别名）**：`users[].grants` 每项 `{ alias, allData, roles[], customData }`：
   - `allData=true`：不套安全角色，看全量；
   - `allData=false` + `roles`：查询连接串带 `Roles=角色1,角色2`，由 Power BI 引擎执行 RLS；
   - `customData`：连接串带 `CustomData=值`，配合模型里 `CUSTOMDATA()` 的动态角色；
   - **客户端请求里传的 roles/customData 一律忽略**，只认服务端授权；
   - 连接池按 `端口 + 角色集 + customData` 隔离，不同权限的用户不会共用连接。
4. **查询模板白名单**：`roles.<role>.allowCustomDax` 为 `false` 时，只能 `POST /api/query {"template":"模板id"}`，自定义 DAX 直接 403。模板定义在 `config.json` 的 `templates`。

## 多模型与别名

- 实例发现：扫描 `%LOCALAPPDATA%\Microsoft\Power BI Desktop\AnalysisServicesWorkspaces\*\Data\msmdsrv.port.txt` 取端口；显示名按 PBIDesktop 窗口标题匹配；Power BI 重启后端口变化会自动重新发现。
- `aliases` 把 pbix 实例名映射成业务别名（默认 `Model → 经营模型`、`Model2 → 预测模型`）。`/api/instances` 只返回当前用户已授权且当前打开的别名。
- 看板页面顶部有模型下拉框，切换即查对应模型。

## 页面模型绑定与预检（配置驱动，无硬编码）

- 页面元数据放在 `config.json` 的 `pages` 节点，页面 HTML 不写死模型名/度量值/表名：

```json
"pages": {
  "finance": { "title": "财务看板", "model": "经营模型", "templates": [],
               "measures": ["KPI.Sales", "KPI.Profit", "KPI.Profit%", "KPI.Cost", "KPI.Discount", "KPI.SalesPrice", "KPI.Qty", "客单价", "客户数", "销售额同比%", "平均折扣率"] },
  "sales":   { "title": "销售看板", "model": "经营模型", "templates": ["kpi.sales"], "measures": [] }
}
```

- 预检在服务端完成：`GET /api/preflight?page=<页面>&pbi=<别名>` → `{ok, pbi, page, required, missing}`。
  - 必需度量值 = `pages.<page>.measures` ∪ `pages.<page>.templates` 中各模板 DAX 引用的 `[度量值]`（自动推导）；
  - 用 `SchemaService` 的 60s 缓存对全模型（所有表）度量值做差集，上千度量值也无压力；
  - 页面加载时只调这一个接口，缺失则提示并中止查询。
- 管理后台「页面与模型」标签：
  - 标题、绑定模型（不绑定则可切换）、使用模板（勾选，自动推导度量值）；
  - 必需度量值：**选择**（从模型 schema 拉取，按表分组、支持搜索勾选）或 **从页面提取**（扫描 HTML 中 `[度量值]` 引用并与模型 schema 匹配，自动填入）。
- 新增页面只需把 `<name>.html` 放进 `www/pages/`，到后台配置绑定/度量值并在「角色与页面」勾选即可，不用改代码、不用重启。

## HTTP API

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/health` | 健康检查（无需登录） |
| GET | `/login` | 登录页 |
| POST | `/api/login` | `{username,password}` → 设置 Cookie |
| POST | `/api/logout` | 退出 |
| GET | `/home` | 我的看板（按角色列出页面） |
| GET | `/pages/{name}` | 看板页面（角色校验，403/跳登录） |
| GET | `/api/me` | 当前用户信息 |
| GET | `/api/instances` | 可用模型别名 |
| GET | `/api/templates` | 当前角色可用查询模板 |
| GET | `/api/pageinfo?name=<页面>` | 页面标题、绑定模型、必需度量值、使用模板 |
| GET | `/api/preflight?page=<页面>&pbi=<别名>` | 服务端度量值预检，返回 `{ok, required, missing}` |
| GET | `/schema?pbi=别名&table=&expressions=1&hidden=1&refresh=1` | 模型结构（概览/下钻，60s 缓存） |
| POST | `/api/query` | `{pbi?, dax?, template?, max_rows?, timeout_seconds?}` |
| GET/POST/PUT/DELETE | `/api/admin/*` | 管理后台接口（仅管理员） |

`/api/query` 响应：`{ pbi, columns, rows, row_count, max_rows, truncated, execution_time_ms }`。

- `max_rows`：默认 1000，范围 1–100000；超过上限按 100000 截断；`truncated=true` 表示可能被截断。
- `timeout_seconds`：默认 60，范围 1–300。
- 每实例并发上限 3，排队超 10 秒返回 429 `busy`。
- 错误码：`no_instance` 503、`need_pbi` 400、`not_found`/`forbidden` 403/404、`dax_error` 400、`dax_denied`/`template_denied` 403、`busy` 429、`upstream_error` 503。

## 管理后台

`http://127.0.0.1:5090/pages/admin`（管理员登录自动进入）：

- **用户与授权**：新增/编辑/重置密码/删除用户；点「授权」按模型别名勾选允许访问、全部数据、安全角色（逗号分隔）、CUSTOMDATA 值。
- **角色与页面**：勾选每个角色可访问的页面、是否允许自定义 DAX、允许的查询模板。
- **模型别名**：给打开的 pbix 设置业务别名。
- **审计日志**：最近 100 条，含登录、查询、越权、管理操作。

配置改动即时写回 `config.json`，用户/角色/别名无需重启生效；端口、host 等启动项需重启进程。

## 发布

```bash
cd PbiGateway
dotnet publish -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -o publish
```

发布后把 `config.json`、`www\` 放到 `publish\` 同级即可分发。注意本机需安装 .NET 8 SDK 8.0.420（`global.json` 已锁版本，避免 SDK 10.0.300 的 Roslyn CET 报错）。

## 故障排查

| 现象 | 检查 |
|---|---|
| 503 `no_instance` | Power BI Desktop 是否打开着 pbix |
| 503 `not_open` | 该别名的 pbix 被关掉了，重新打开即可 |
| 400 `need_pbi` | 用户有多个授权模型，请求需带 `pbi` 别名 |
| 403 `forbidden` | 该用户没有这个别名的授权，或角色没有该页面 |
| 403 `dax_denied` | 角色不允许自定义 DAX，改用 `template` |
| 401 | 会话过期或网关重启过，重新登录 |
| 同事打不开 | 防火墙放行 `PbiGateway.exe`（5090 端口）；本机 IP 是否变化 |
| 端口被占用 | 改 `config.json` 的 `port` 后重启，或结束占用进程 |

## 已知限制 / 后续

- 会话存内存，重启后需重新登录；审计日志为本地文件，未做滚动归档。
- 实例显示名依赖窗口标题匹配，窗口标题为空时回退 `PowerBI-端口`。
- 行级权限（RLS）只沿模型关系方向传播：维度表上的度量（如客户数）不会被另一张维度表的角色过滤自动裁剪，建模时需注意或给相关表加角色过滤。
- 暂未做 HTTPS、Windows 服务化、模板参数化（当前模板为固定 DAX）。

## 审计日志字段

- `logs/audit.log` 每行一条 JSON；`query` / `query_error` / `dax_denied` / `template_denied` / `page_denied` / `login_ok` 等事件记录 **`ip`（客户端地址）** 与 **`sid`（会话 ID 前 8 位，用于区分同账号的多个登录会话；不存完整令牌避免日志泄露会话）**。
- 管理后台「审计日志」标签会展示 `ip` 与 `sid`，可据此区分同账号的不同人操作。

## AI 智能问数与 AI 分析

- 入口：finance / sales 看板顶部的「AI 智能分析」独立区块；右上角「AI 设置」填写各自的接口地址 / 模型 / API Key（仅存浏览器 localStorage，经网关代理转发，不落盘、不写日志）。
- 支持三类接口：OpenAI 兼容（`/chat/completions`）、Anthropic（`/v1/messages`）、Google Gemini（`generateContent`）。
- 防幻觉机制：
  1. 语义目录（`config.json` 的 `semantic`，管理后台「语义与 AI」可维护）：指标（id/中文名/口径/格式）+ 维度（key/表/列/取值，取值按当前用户 RLS 实时查询）。
  2. AI 不写 DAX，只输出 JSON 查询计划 `{dimensions, measures, filters, sort, limit}`；网关校验白名单并编译成确定性 DAX，以当前用户会话执行（RLS、审计、限制全部生效）。
  3. 智能问数继承当前切片器 / 图表联动筛选；AI 追加筛选只能取该维度可选值。
  4. AI 分析可自动追加最多 2 次受控查询（同样走计划校验与执行）。
  5. 回答/分析中的数字与查询结果做溯源校验；未核对的数字会在页面标黄提示，并触发一次重写。
- 接口：`GET /api/ai/catalog?page=`、`POST /api/ai/chat`、`POST /api/ai/ask`、`POST /api/ai/analyze`、`GET/PUT /api/admin/semantic`。
- 权限：仅 `allowCustomDax=true` 的角色可用（finance / sales）；`viewer` 禁用；目录与筛选值受用户模型授权与 RLS 约束。

## 启动输出与容量

启动（双击 `start-gateway.bat` 或运行 `PbiGateway.exe`）时控制台自动打印本机与局域网地址，例如：

```
本机访问   : http://127.0.0.1:5090/
局域网访问 : http://10.37.115.15:5090/
管理后台   : http://127.0.0.1:5090/pages/admin
模型并发上限: 3 / 模型，排队超 10 秒返回 429
```

- 局域网地址自动枚举当前活动的 IPv4 网卡（可能有多行），无需手动查 IP。
- 并发：`config.json` 的 `maxConcurrencyPerModel`（默认 3，每个模型实例同时执行的查询数）与 `queueTimeoutSeconds`（默认 10，排队超时返回 429）。
- 实测（本机模型、轻量聚合查询）：60 个并发查询 519ms 全部 200，p95 约 507ms；瓶颈是 Power BI Desktop 本地引擎，建议同时在线 10–20 人、重查询错峰；页面 60 秒自动刷新会按打开人数放大查询量，可按需调大并发或加大刷新间隔。
