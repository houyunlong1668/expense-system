# 基于 Web 的财务报销管理系统（毕业设计）

> 技术栈：ASP.NET Core Web API (.NET 10) + EF Core (`MySql.EntityFrameworkCore`) + MySQL 8（Docker） + JWT + Vue 3 + Vite + Element Plus + Pinia

## 目录结构

```
expense-system/
├── ExpenseSystem.slnx          # 解决方案文件（.NET 10 CLI 默认 XML 格式）
├── global.json                 # 锁定 .NET SDK 10.0.201
├── docker-compose.yml          # MySQL 8 数据库容器编排
├── migrations-init.sql         # EF Core 离线导出的完整建表 DDL（核对表结构用）
├── src/
│   └── ExpenseApi/             # 后端 API 工程
│       ├── Controllers/        # 控制器（Auth、Dictionaries、Claims）
│       ├── Data/               # AppDbContext 与 DbSeeder 种子数据
│       ├── DTOs/               # 请求/响应数据传输对象
│       ├── Middleware/         # 全局业务异常中间件（统一 ApiResult 格式）
│       ├── Migrations/         # EF Core 迁移（InitialCreate + 流程基础加固）
│       ├── Models/             # 12 张核心业务表实体与枚举（含审批节点快照表）
│       └── Services/           # 业务逻辑层（Controller → Service → EF Core）
├── docs/
│   ├── 业务流程规则定稿.md      # 状态机、审批快照、发票查重、预算占用、事后稽核与看板口径基准
│   ├── 系统测试与部署说明.md    # 启动步骤、WSL 内存配置、自动化测试矩阵与结果、已知限制
│   ├── 手工测试用例清单.md      # 67 条浏览器手工验收用例（A-I 九组，含答辩演示顺序）
│   ├── 移动端适配说明.md        # 响应式断点、页面覆盖矩阵与手机/平板验收步骤
│   └── 部署上线说明.md          # 阿里云生产环境架构、访问地址、运维与备份说明
├── tests/
│   ├── smoke-readonly.ps1       # 只读冒烟检查（登录、角色权限、跨部门/跨用户数据隔离，不写业务数据）
│   └── ExpenseApi.Tests/        # 后端集成测试（xUnit + WebApplicationFactory + 独立测试库 expense_db_test）
├── .github/workflows/ci.yml     # CI：后端构建+集成测试（MySQL 服务）、前端构建+单元测试
├── CLAUDE.md                    # 面向 AI 编程助手的仓库说明（命令、架构与关键约定）
└── web/
    └── expense-web/            # 前端 Vue 3 + TypeScript 工程
```

## 一、启动数据库（Docker）

你的机器上 `docker` 默认上下文是 `wsl`（指向 `tcp://127.0.0.1:2375`，即 WSL 里运行的 Docker 守护进程），没有安装 Windows 版 Docker Desktop。

### 方式 A（最推荐）：直接在 WSL 终端里用 Docker Compose

1. 打开 WSL 发行版终端，先确认 Docker 服务已启动（若未启动执行 `sudo service docker start`）。
2. 在 WSL 终端进入项目目录并启动 MySQL 8：

   ```bash
   cd "/mnt/f/毕业设计/expense-system"
   docker compose up -d
   docker compose ps   # 看到 STATUS 为 healthy 即可
   ```

容器信息：
- 容器名：`expense-mysql`，镜像：`mysql:8.0`
- 映射端口：`3306`（数据库内网外网连接串默认 `127.0.0.1:3306`，WSL2 默认开启 localhost 转发，Windows 后端可直接连）
- 数据库名：`expense_db`，本地演示 root 密码见 `docker-compose.yml`（与本地 `appsettings.Local.json` 中 `DefaultConnection` 一致；该本地文件不提交仓库）
- 若 Windows 连不上 3306，请检查 `DOCKER_HOST`/docker context，或在 WSL 里查容器 IP 后改本地 `appsettings.Local.json` 中的 `Server`。
- **注意 WSL 休眠与内存**：本机 WSL 在没有任何终端窗口驻留时会自动关闭 VM，导致 `127.0.0.1:2375` 拒绝连接（即使配置了 `restart: unless-stopped` 容器也会随 VM 一起停）。开发调试时保持一个 WSL 终端窗口即可，不要保留循环重试启动 WSL 的后台脚本，否则会反复触发冷启动并推高内存。当前已在 `~/.wslconfig` 限制 `memory=2GB`、`processors=2`、`swap=2GB` 并关闭 WSLg（`guiApplications=false`），原配置备份在 `../_环境备份/wslconfig-20261224.bak`。

### 方式 B：在 Windows PowerShell / Git Bash 里用 `docker` 命令

前提：WSL 里的 Docker 已启动并监听了 TCP 2375（你当前 `wsl` context 的配置）。

```bash
cd /f/毕业设计/expense-system
docker compose up -d
docker compose ps
```

如果提示 `tcp://127.0.0.1:2375 ... connection refused`，说明 WSL 中的 Docker 服务还没启动。

## 二、数据库迁移与初始化

后端在 `Development` 环境启动时会**自动执行 `MigrateAsync()` 建表并写入初始种子数据**（部门、5 角色账号、6 个费用科目、3 档审批规则、当月/下月部门预算），只要数据库容器先启动即可。

也可以用 EF Core 命令手动执行迁移（效果相同）：

```bash
cd src/ExpenseApi
dotnet ef database update
# 后续修改实体后生成新迁移：
# dotnet ef migrations add AddSomeFeature
```

## 三、启动后端

```bash
cd src/ExpenseApi
dotnet run
```

- API 地址：`http://localhost:5083`
- Swagger 文档（可直接在页面 Authorize 粘贴 Token 调试接口）：`http://localhost:5083/swagger`

### 敏感配置（连接串 / JWT 密钥）

仓库中的 `appsettings.json` 只保留非敏感默认值，**不包含数据库密码和 JWT 密钥**。本地开发在 `src/ExpenseApi/appsettings.Local.json` 中配置（已被 `.gitignore` 忽略，发布时不会带入产物）：

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=127.0.0.1;Port=3306;Database=expense_db;Uid=root;Pwd=你的本地数据库密码;CharSet=utf8mb4;"
  },
  "Jwt": {
    "Issuer": "ExpenseSystem",
    "Audience": "ExpenseSystemUsers",
    "Key": "至少32字节的随机密钥",
    "ExpireHours": 12
  }
}
```

也可以不创建本地文件，直接使用环境变量（优先级高于本地文件）：
`ConnectionStrings__DefaultConnection`、`Jwt__Key`。若缺少配置，后端会给出明确的启动错误提示。

- 登录接口已按客户端 IP 限流（每分钟最多 20 次尝试，超出返回 429）；登录失败统一返回“用户名或密码错误”，避免账号枚举。
- 自助只读冒烟检查（不写业务数据）：
  ```powershell
  pwsh -NoProfile -ExecutionPolicy Bypass -File tests/smoke-readonly.ps1
  ```
  默认检查 `http://localhost:5083`，可用 `-BaseUrl` 指向其他实例；演示密码可用环境变量 `EXPENSE_DEMO_PASSWORD` 覆盖。脚本会发起 10 次登录请求，若一分钟内连续多次运行触发 429 限流，等待 1 分钟后重试即可。
- 后端集成测试（25 条，需 MySQL 容器已启动；自动重建独立测试库 `expense_db_test`，库名必须以 `_test` 结尾，不会触碰演示库 `expense_db`；可用 `EXPENSE_TEST_CONNECTION` 覆盖连接串）：
  ```bash
  dotnet test tests/ExpenseApi.Tests/ExpenseApi.Tests.csproj
  ```
  覆盖登录与 JWT 实时失效、权限与数据隔离、草稿校验、审批快照/驳回重提/撤回、财务拒绝打款、并发审批、预算硬拦截、发票占用释放、附件安全、事后稽核、统计口径、管理后台与看板范围。

## 四、启动前端

```bash
cd web/expense-web
npm install
npm run dev
```

- 浏览器访问：`http://localhost:5173`
- Vite 已配置 `/api` 代理转发到 `http://localhost:5083`，无跨域困扰。
- 生产构建：`npm run build`（含 `vue-tsc` 类型检查）
- 前端单元测试（Vitest，13 条，覆盖税额舍入、日期格式化、状态标签映射与移动端底部导航配置）：`npm test`
- 响应式适配：桌面端（>992px）固定侧边栏 + 表格；平板/手机（≤992px）左侧菜单切换为悬浮胶囊底部导航栏（按角色显示 3~4 个主入口，当前项胶囊高亮，「更多」打开完整菜单抽屉）+ 卡片列表；手机（≤520px）汇总卡片单列、弹窗不超出视口、按钮全宽。完整断点与页面覆盖见 [`docs/移动端适配说明.md`](docs/移动端适配说明.md)。

## 五、预置演示账号（统一初始密码：`123456`，与登录页一键填入及 `DbSeeder.cs` 一致）

| 账号 | 姓名 | 角色 | 所属部门 | 用途 |
|---|---|---|---|---|
| `employee` | 李小明 | 员工 | 研发部 | 填报销、传发票明细 |
| `manager` | 孙经理(研发) | 部门主管 | 研发部 | 审批研发部单据（看不到市场部单据）；本人报销由研发副主管审批 |
| `manager2` | 李经理(研发副主管) | 部门主管 | 研发部 | 研发部第二主管：与 manager 互相回避自审，使主管本人也能提交报销并演示 3 级大额审批 |
| `finance` | 钱会计 | 财务 | 财务部 | 财务复核、待打款与报表 |
| `leader` | 赵总(分管领导) | 分管领导 | 综合管理部 | 1 万元及以上大额报销终审 |
| `admin` | 系统管理员 | 系统管理员 | 综合管理部 | 用户、审批规则、部门预算维护 |
| `market_mgr` | 周经理(市场) | 部门主管 | 市场部 | 用于对比测试跨部门数据隔离 |
| `market_emp` | 吴小芳 | 员工 | 市场部 | 测试数据隔离的另一部门员工 |

## 六、当前开发进度与已验证情况

> 流程与状态机的完整口径以 [`docs/业务流程规则定稿.md`](docs/业务流程规则定稿.md) 为准（含 8 状态迁移表、审批快照、发票查重状态边界、预算跨月规则、事后稽核与实时看板口径等）。手工验收请使用 [`docs/手工测试用例清单.md`](docs/手工测试用例清单.md)。

**已完成（阶段②③④⑤，已实库验证）**：
- **12 张核心表**（新增 `ClaimApprovalSteps` 审批节点快照表，与规则模板表分离）的 EF Core 实体、`DECIMAL(18,2)` 精度、唯一约束、索引、外键删除策略，包含 `InitialCreate` 与 `HardenWorkflowFoundation` 两个迁移，并已同步导出 `migrations-init.sql`。
- 后端三层架构、JWT 认证、角色与部门声明、统一 `ApiResult`、业务异常中间件、Swagger JWT 支持。
- 流程基础与并发加固：
  - 状态机为 8 态：拆分 `Withdrawn`（已撤回，可重提）与 `Cancelled`（已作废，终态）；新增 `AuditRejected`（已稽核驳回，终态：释放预算但继续占用发票号）；统一 `ClaimStatusSets` 明确“占用预算/发票号（含稽核驳回）/可编辑”的状态集合。
  - 审批链快照机制：主表增加 `RuleGroupId`（追溯用无 FK）、`CurrentApproverRole`、`BudgetMonth`（预算月份提交时锁定）；快照表含 `Round`、`StepNo`、`ApproverRole`、`NodeStatus`（含 `Skipped` 未审结），步骤号连续重排。
  - 并发与唯一性防线：`ExpenseClaims.Version` 乐观并发令牌（业务更新时需手动 `Version++`）；`ApprovalRecords(ClaimId, Round, StepNo)` 与 `ClaimApprovalSteps(ClaimId, Round, StepNo)` 联合唯一索引；并发冲突统一返回 HTTP 409 `ApiResult`。
  - 接口与输入防线：模型校验失败统一包装为 `ApiResult`（HTTP 400 + `message`）；单号 `ClaimNo` 生成捕获 MySQL 1062 自动重试；草稿创建校验用户启用状态、本单内发票号规范化（去空格转大写）查重、明细 ≤50 行、开票日期不晚于当天且不超 2 年。
  - JWT 实时权限校验：`OnTokenValidated` 每次请求查库核对 `IsActive`、角色、部门与 `TokenVersion`，停用/改角色/调岗/重置密码后旧 Token 立即失效（401；升级前未带 `tokenVersion` 声明的旧 Token 需重新登录）。
- 种子数据（5 角色账号 + 跨部门对照账号、4 个部门、6 个科目、3 档金额审批规则 `[0,1000)` / `[1000,10000)` / `[10000,+∞)`、当月与下月预算）。
- **草稿闭环接口**：
  - 详情 `GET /api/claims/{id}`（返回明细、附件元数据、当前轮审批节点快照、全部审批记录；权限：本人、本部门主管、财务、分管领导、Admin 可查，跨部门越权返回 403）。
  - 修改 `PUT /api/claims/{id}`（仅本人且状态为 `Draft/Rejected/Withdrawn`；请求携带 `Version` 做版本比对，不一致返回 409，通过后 `Version++`；明细全量替换重算汇总，修改后保持原状态不变）。
  - 删除草稿 `DELETE /api/claims/{id}`（仅本人且 `Draft` 状态可物理删除；`Rejected/Withdrawn` 只能作废不能物理删）。
  - 作废 `POST /api/claims/{id}/cancel`（仅本人且 `Rejected/Withdrawn → Cancelled` 终态，不可再改/删/提交）。
  - 发票占用预检 `POST /api/claims/invoice-check`（只查 3 种占用状态单据，只返回冲突发票号与占用单数，不泄露他人单据信息）。
  - 角色边界：`Admin` 不可新建/修改/删除业务报销单（后端 403 拦截，前端菜单/路由也已隐藏对应入口）。
- 前端：
  - 抽取共享表单组件 `src/components/ClaimForm.vue`（新建/修改复用），新增单行税额预览、发票占用预检按钮与冲突提示、50 行上限控制；修正默认开票日期为本地日期（`format.ts`），税额预览改为整数分逐行舍入再加总（与后端 `decimal.Round` 完全一致）。
  - 新增报销详情页 `ClaimDetailView.vue`、修改页 `ClaimEditView.vue`（支持版本冲突提示重新加载）；我的报销列表增加「详情 / 修改 / 删除 / 作废」操作列与状态条件显示；403 提示优先展示后端具体原因。
  - 已接入：我的报销「提交审批/撤回」、附件上传下载删除、审批待办/历史（同意/驳回）、财务待打款/确认打款、站内通知中心（未读铃铛/单条已读/全部已读）、部门预算管理页（`/admin/budgets`：月份切换、预算总览卡片、部门执行率、历史在途占用展示、Admin 设置/调整预算弹窗、Finance 只读）。
  - 阶段⑤页面：`/stats` 统计报表（近 3/6/12 个月，ECharts 月度金额+笔数趋势、部门排行、科目占比饼图，Finance/Leader/Admin 可见）；`/admin/rules` 审批规则（按优先级展示、覆盖区间检查、新建/编辑弹窗动态增删排序审批级、启用/停用、删除）；`/admin/users` 用户管理（搜索/角色筛选、新增、编辑角色/部门/启停、重置密码，当前管理员编辑时锁定敏感字段）；`/admin/categories` 费用科目（新增/编辑、默认税率百分比输入、启停、编码不可变）；工作台增加对应快捷入口。
  - 角色化实时报销进度看板（工作台 `/dashboard`）：员工看到“我的报销进度”、主管看到“本部门审批与报销进度”、财务看到“全公司财务复核与打款进度”、领导看到“全公司大额终审与报销进度”、管理员看到全公司运行总览；顶部“下一步提示”按角色/状态生成首条优先事项与直达入口，下方单据卡片展示四段审批流程进度轨（提交申请 → 多级审批 → 财务打款 → 事后稽核/稽核驳回）、待你处理标记与建议动作，已完成/已稽核驳回/已作废等办结单据自动折叠收入“已办结单据收纳”区；右栏展示最近通知与流程速览；顶部消息铃铛与看板共享同一条 SSE 实时刷新连接，并保留 30 秒兜底轮询与窗口聚焦刷新。
  - 事后稽核页（`/audit`，Admin/Finance）：按待稽核 / 已通过 / 造假驳回 / 全部筛选已归档单据；稽核弹窗支持“稽核通过（保留归档并留痕）”与“认定造假，驳回并追回”（必填原因）；展示稽核意见、稽核人与时间；单据详情页对已完成单据提示可事后稽核，对有稽核驳回单据显示终态警示；员工看板显示造假驳回高危提示与稽核结果通知。
- **阶段②③④⑤后端**：
  - 附件服务：白名单 + 文件头魔数 + ≤5MB 校验，GUID 存储，下载按数据权限鉴权；上传/删除与单据主表 `Version` 联动。
  - 提交/撤回/审批/打款/通知：预算行与单据行双锁防超占、审批链快照、驳回/撤回释放预算与发票号、按角色与部门隔离待办、站内通知落库。
  - 财务复核与拒绝打款：`POST /api/finance/payments/{id}/confirm`（确认打款→Completed）；`POST /api/finance/payments/{id}/reject`（仅 Finance，原因必填 1~500 字；与确认打款共用单据主表行锁，并发时仅一个生效；退回→Rejected，写审批记录 `ApproverRole=Finance/Action=Rejected/StepNo=本轮最大节点+1`，释放预算与发票占用，通知申请人含退回原因；申请人可修改后按 Round+1 重提）。前端财务待打款列表与详情页均提供「拒绝打款」入口与原因必填弹窗。
  - 预算管理：`GET /api/budgets?month=yyyy-MM`（Admin/Finance 可查，默认当月；返回全公司总预算/总已用/总剩余/整体执行率/历史在途总额与各部门明细，未设置预算的月份也返回全部部门并标记未设置）；`PUT /api/budgets/{departmentId}?month=yyyy-MM`（仅 Admin，不存在则新建、存在则更新）；已用额度实时聚合三种占用状态，跨月仍在途单据单独展示且不重复扣本月；预算下调不得低于当月已用。
  - 并发修复（2026-12-24）：审批、提交、撤回、打款、附件上传/删除统一改为**先 `SELECT ... FOR UPDATE` 锁单据主表行，再读写节点/记录/通知等子表**；预算维护固定“先部门行、再预算行”锁顺序，与提交审批侧预算行锁配合串行化；MySQL 死锁 1213 / 锁等待超时 1205 统一映射为 HTTP 409；附件上传在同一行锁内校验旧 `Version`、数量上限并只递增一次，堵住同版本并发越权。
  - 阶段⑤后端：
    - 统计报表 `GET /api/stats/overview?months=1..24`（Finance/Leader/Admin）：只统计 `Completed` 且 `CompletedAt` 在近 N 个自然月内的单据；趋势按月连续补零，部门排行按金额降序，科目占比按 `ExpenseItems` 明细行金额聚合（不是主科目）；返回总额、总税额、笔数、单均金额。
    - 审批规则 `/api/admin/rules`（仅 Admin，GET/POST/PUT/DELETE）：维护时必须配置 1~8 级审批步骤，角色白名单仅 DeptManager/Finance/Leader；区间 `[MinAmount, MaxAmount)` 且 MaxAmount 可为 null 表示无上限；启用规则之间不得重叠（创建/编辑在事务内 `FOR UPDATE` 锁定规则表串行校验）；编辑重建步骤先删后插避免联合唯一索引冲突；删除模板不影响历史单据快照。
    - 用户管理 `/api/admin/users`（仅 Admin，GET/POST/PUT + `POST /{id}/reset-password`）：新账号密码 PBKDF2 哈希；角色/部门/启停变更后旧 JWT 在下一次请求立即 401；禁止当前管理员修改自己的角色/部门/启停，保证至少保留一名启用管理员；重置密码后旧密码立即失效，且 `TokenVersion` 自增使已签发的旧 JWT 在下一次请求立即 401。
    - 费用科目 `/api/admin/categories`（仅 Admin，GET/POST/PUT）：编码去空格转大写且唯一、创建后不可变；默认税率 0~1（库中 `DECIMAL(5,4)`）；支持名称/税率/排序/启停修改，停用后新建报销不可选、历史与统计不受影响。
    - 实时进度看板：`GET /api/dashboard/overview` 按登录角色返回数据范围统计、`下一步提示`、最多 8 张重点单据（进度说明 + 当前轮审批快照 + 待你处理/建议动作）与最近 5 条通知/未读数；`GET /api/dashboard/stream` 为 SSE 实时刷新流（connected 初始事件 + 15 秒心跳 + 业务写操作广播 `event: refresh`）。单例 `ProgressEventBus` 使用容量 1（DropOldest）通道合并并发事件，前端同一标签页共享连接并带指数退避重连、30 秒兜底轮询与窗口聚焦刷新；工作台与消息铃铛同时实时更新。
    - 事后稽核（8 状态机新增 `AuditRejected` 终态）：`GET /api/audits/claims`（仅 Finance/Admin）返回已归档与已稽核驳回单据及稽核状态/意见/稽核人；`POST /api/audits/{claimId}` 提交 `{ result: Passed|Rejected, comment, version }`。通过 → 保持 `Completed` 并在 `ApprovalRecords` 追加本轮快照之后的 `Approved` 审计记录；造假驳回 → 必填意见，追加 `Rejected` 审计记录（前缀“事后稽核认定造假驳回：”），状态转 `AuditRejected`、保留 `CompletedAt`、`Version++`、释放预算占用、**发票号继续占用**防重复报销、从统计报表剔除、通知申请人并提醒其他财务追回。仅支持单次终局稽核，并发“通过 vs 造假驳回”由主表行锁 + Version + 唯一索引保证只有一个生效；已稽核驳回单据不可编辑/重提/撤回/作废/再次稽核。

**已通过的自动化与实库验证**：
- `dotnet build`：0 警告、0 错误；前端 `npm run build`：`vue-tsc` 类型检查与 Vite 打包通过。
- 自动化回归测试（2026-12-26 新增，2026-12-31 补充安全/缺陷回归至 25 条）：`dotnet test tests/ExpenseApi.Tests/ExpenseApi.Tests.csproj` 25 条集成测试全部通过（真实 MySQL 8 独立测试库 `expense_db_test`）；`npm test` 13 条 Vitest 单元测试全部通过；`.github/workflows/ci.yml` 提供同口径 CI 流水线。
- 移动端响应式适配（2026-12-26 完善）：登录、主布局（移动端底部导航栏 +「更多」完整菜单抽屉）、工作台、我的报销、新建/修改、报销详情（含发票明细/附件卡片）、审批待办/历史、财务打款、事后稽核、部门预算、审批规则、用户管理、费用科目全部支持手机/平板；可对照 [`docs/移动端适配说明.md`](docs/移动端适配说明.md) 在 375/390/768/1024 宽度下逐项验收。
- 真实 MySQL 8（Docker 容器 `expense-mysql`）：`MigrateAsync()` 从空库跑通全部迁移并写入种子数据，验证 12 张业务表与唯一索引落库。
- 第①②步冒烟测试通过：正确密码登录 200、错误密码 401、停用账号后旧 JWT 立即 401、模型校验统一 400 `message`、本单重复发票号拦截、未来开票日期拦截、3×100@13% 税额逐行舍入后求和为 34.50、跨草稿同票号允许暂存。
- 第③步草稿闭环端到端测试（9 组场景全过，测试后数据清零）：创建返回完整详情且发票号大写规范化；6 类账号详情权限矩阵符合隔离规则；修改明细全量替换后 DB 明细无残留且 `version` 递增；旧版本号更新返回 409；修改时重复发票被拒绝且原明细不受影响；Admin 新建报销 403；发票预检对草稿与审批中状态区分准确；已驳回可改（保持原状态）/禁删/可作废，`Cancelled` 终态禁改/禁删/禁再作废；草稿删除后主表与明细均清空且再查 404。
- 阶段②③④主链路 + 并发实库测试（2026-12-24 全部通过，测试后库内单据/审批记录/通知/附件均清零，预算恢复 50000）：
  - 附件：合法 PDF 上传版本递增、伪装后缀魔数拦截 400、超 5MB 400、非本人 403、越权下载 403、本人下载哈希一致。
  - 流程：小额 1 级直达待打款/打款完成；大额 3 级审批、空意见驳回 400、节点快照 `Approved/Rejected/Skipped`、驳回释放预算、跨档重提 Round=2；撤回与重提；主管本人提单审批人预检 400；超预算硬拦截 400。
  - 并发：5 路并发审批恰好 1 成功 4 拒绝且仅 1 条审批记录；2 张各 500 并发抢剩余 600 额度恰好 1 成功；同版本 2 路并发附件上传 1 成功 1 个 409 且仅 1 个附件；5 路并发打款 1 成功 4 拒绝；审批与撤回并发无 500/死锁且最终状态一致。
- 阶段④预算管理接口实库测试（2026-12-24 全部通过，测试后临时预算/单据清零，市场部当月预算恢复 50000）：
  - 权限：Admin/Finance 可查，员工/主管/领导查询 403；Finance/主管修改 403；非法月份、负数、超上限均 400。
  - 聚合与维护：当月 4 部门总预算 200000、已用 0；未设置月份返回 4 个未设置部门；Admin 新建“2027-02 市场部”并调整 `12345.675 → 12345.68`（四舍五入到分），0 元可保存。
  - 实时与下限：草稿不占预算；提交 1000 元后已用 1000/剩余 49000/执行率 2.0%/占用 1 笔；下调到 500 被 400 拦截，下调到等于已用 1000 允许并显示剩余 0、执行率 100%。
  - 历史在途：700 元在途单据移到上月后，本月已用仍 0、剩余 50000、历史在途 700（1 笔仅展示不扣额）；上月视图已用 700、占用 1 笔。
  - 并发预算防线：预算 1500 下同时“下调到 500”和“提交 1000 元”，响应为 200/400 恰好一成一败，最终预算 500、已用 0，未出现已用超预算。
  - 财务拒绝打款补充测试（2026-12-24 通过，保留既有正常单据基线占用）：主管调用拒绝 403、空白原因 400、旧 Version 409；财务拒绝成功转 Rejected，审批记录第 2 步 Finance/Rejected 且含退回原因，预算占用从基线+600 释放回基线，待打款列表移除，申请人收到含原因通知，重复拒绝 400；修改同一发票号后重提 Round=2 成功（预算基线+650）；并发“确认打款 vs 拒绝打款”恰好一个 200、一个 400/409，无 500，状态与占用一致。
  - 实时进度看板测试（2026-12-24 D1-D7 全部通过，保留既有正常单据）：7 角色范围/提示文案正确，管理员待办为 0；员工草稿触发“待我处理+1/待完善提交”提示与卡片；提交后主管待我审批+1 并出现“去审批”卡片；市场部单据不泄漏给研发主管/员工；主管通过后员工转待打款提示、财务待打款+1/去复核打款；财务退回后员工卡片显示“财务打款复核已拒绝/去修改重提”并收到含原因未读通知；大额单到终审时领导待我审批+1、卡片显示第 3/3 级等待分管领导/去终审；SSE 直连与 Vite 代理均返回 connected/retry 心跳，新增草稿后实时收到 `type=claim` 的 refresh 事件；测试数据清理后原正常单据不受影响。
  - 事后稽核测试（2026-12-24 A/B/C 与终态防重全部通过，保留既有正常单据）：仅 Finance/Admin 可查稽核列表与提交（其余 403）；管理员“通过”后保持 Completed、追加 Admin/Approved 审计记录、预算继续占用、重复稽核 400；财务“造假驳回”空意见 400/旧版本 409，成功后转 AuditRejected（已稽核驳回）、保留完成时间、追加 Finance/Rejected 审计记录，预算占用释放 800、统计金额/笔数同步剔除、员工看板出现造假驳回提示/终态卡片/含原因通知；发票号仍被预检与提交拦截，复用草稿提交被拒；已稽核驳回单据修改/重提/撤回/作废/再次稽核均 400；并发“管理员通过 vs 财务造假驳回”恰好一个 200、一个 400/409，仅 1 条稽核记录且状态与预算一致。
  - manager2 专项验收（2026-12-24 通过，保留既有草稿/单据）：`manager` 本人提交 10000 元成功（三级链）；`manager2` 待办+1 并显示“去审批”，`manager` 待办不增加且卡片不可操作；`manager2` 通过第 1 级（审批人姓名=李经理(研发副主管)）→ 财务第 2 级 → 领导第 3 级终审 → 待打款 → 财务确认打款 → 已完成；三级审批记录顺序完整；清理测试数据后预算占用恢复基线。
  - 阶段⑤统计与管理后台接口实库测试（2026-12-24 全部通过，测试后临时单据/用户/科目/规则全部清理，种子数据保持 8 用户/6 科目/3 规则）：
  - 审批规则：非 Admin 403；启用区间重叠 400；Employee 角色/最高≤最低/空步骤 400；停用规则可新建并编辑重建 3 级步骤，开启时重新校验重叠；删除测试规则后种子 3 条完整保留。
  - 费用科目：非 Admin 403；税率 >1 与非法编码 400；小写编码自动转大写；重复编码 409；修改名称/税率/排序/停用成功且编码不变。
  - 用户管理：非 Admin 403；非法账号/短密码 400；新增用户可登录、重复账号 409；当前管理员自降权/自停用 400；改角色+部门后旧 Token 立即 401；停用后登录与旧 Token 均 401；重置密码后旧密码 401、新密码 200、已签发旧 Token 立即 401。
  - 统计报表：仅 Finance/Leader/Admin 可查；构造 2 笔已完成（800 交通 3% + 1200 招待 6%）和 1 笔审批中 999 元，统计仅计入 2 笔：总额 2000、税额 91.22、均额 1000、当月趋势 2000/2 笔；部门排行市场部 1200 > 研发部 800；科目占比业务招待费 60% / 市内交通费 40%；`months=0/25` 返回 400。

**安全与体验加固（2026-12-25 复审）**：
- 敏感配置移出 `appsettings.json`，改用被忽略的 `appsettings.Local.json` 或环境变量；JWT 密钥强制至少 32 字节。
- 登录接口按 IP 限流（20 次/分钟），账号不存在/停用/密码错误统一提示，降低暴力破解与账号枚举风险。
- 审批动作与稽核结论增加枚举合法性校验；删除草稿时同步清理磁盘附件，杜绝孤儿文件。
- 重置密码后旧 JWT 经 `TokenVersion` 实时比对立即 401；匿名健康检查仅返回 `{status, service}`；SSE 刷新事件不再携带单据 `claimId`。
- 容器内 Nginx 统一追加 `Content-Security-Policy`、`X-Frame-Options: DENY`、`Permissions-Policy` 等安全响应头；GitHub Actions 固定到 commit SHA，部署工作流 `ref` 改为经环境变量传值并做字符白名单校验。
- 提交/重提与修改草稿时单据 `DepartmentId` 同步为申请人当前部门（管理员调岗后预算与审批归属不漂移）；明细税率按 `DECIMAL(5,4)` 先舍入再算税额；报销标题禁止纯空格。
- 财务回避：存在其他启用财务人员时禁止复核/打款本人报销单；本人提交的单据不进入本人事后稽核列表。仅配置单一财务账号的演示环境保留本人打款能力，避免待打款单据无人可办。
- 前端：统计页 ECharts 改为按需注册（统计页 chunk 由约 1.1MB 降至约 556KB）；我的报销、用户管理、事后稽核、审批历史增加前端分页；报销详情路由允许 Admin 查看，修改页仅申请人本人可见。
- 只读冒烟脚本 `tests/smoke-readonly.ps1`：37 项检查全部通过（登录、角色权限、跨部门/跨用户隔离，不修改业务数据）；核查时未执行会写入测试单据的全量工作流脚本，以保护现有演示数据。

**技术选型与踩坑备注（写论文或排查问题时用得上）**：
- MySQL 驱动选用 Oracle 官方 `MySql.EntityFrameworkCore` 10.0.12，而非 Pomelo（Pomelo 稳定版停留在 EF Core 9）。
- Swashbuckle 10.x 使用 `Microsoft.OpenApi` 2.x，命名空间为 `Microsoft.OpenApi`。
- **Record DTO 验证特性必须标 `[param:]` 而非 `[property:]`**：ASP.NET Core 对位置记录（positional record）主构造函数属性上的验证特性会直接抛 `InvalidOperationException`（500）。骨架原代码写了 `[property:]` 导致草稿接口实跑必崩，本次已全部改为 `[param:]`。
- **MySQL 迁移删改外键依赖索引的顺序**：InnoDB 外键要求存在以该列开头的索引，EF 默认“先 DropIndex 再 CreateIndex”会报 `needed in a foreign key constraint`，因此 `HardenWorkflowFoundation` 手动调整为**先建新索引再删旧索引**（`Down()` 回滚同理）。另外 MySQL DDL 不支持事务回滚，迁移失败要检查是否已执行部分 DDL。

## 七、生产环境部署（已上线）

生产环境已部署在阿里云 ECS `120.26.250.125`（Ubuntu 26.04 + Docker），通过宿主机 Nginx 提供 HTTPS（Let's Encrypt，SAN 覆盖 `www` 与 `api`，每日自动续期），容器编排为 `mysql + api + web`（独立 `docker-compose.prod.yml`，数据与附件使用 Docker 卷持久化并每日备份）：

- 线上地址：**`https://www.ikonwmyself.online`**（`https://api.ikonwmyself.online` 同样可用；HTTP 自动跳转 HTTPS）
- 健康检查：`https://www.ikonwmyself.online/api/health`
- 自动部署：发布 GitHub Release 后由 [`.github/workflows/release-deploy.yml`](.github/workflows/release-deploy.yml) 自动构建并部署到服务器
- 完整架构、部署/更新/备份命令与上线说明见 [`docs/部署上线说明.md`](docs/部署上线说明.md)

## 八、交付与后续准备

0. **毕业论文与手工测试记录（已生成）**：`../毕业论文/毕业论文正文.docx` / `.md`（约 2.3 万字、7 章、12 张表、21 张图：6 张设计图 + 15 张运行截图，Word 打开后右键目录“更新域”可生成页码）；`../毕业论文/手工测试记录.docx` / `.md`（67 条手工用例全部填写结果并嵌入 15 张截图）；`../毕业论文/截图/` 为原始高清截图。
1. **开题报告材料包（已同步）**：`../开题报告材料包/开题报告材料包.md` 与 `.docx` 已更新为最终实现口径（12 张表、8 状态机含已稽核驳回、审批快照、预算硬拦截、并发防线、财务拒绝打款、事后稽核造假驳回、实时进度看板、8 个演示账号及阶段⑤后台与统计报表）；`图表/` 下 7 张 PNG/SVG 已重新生成，修改源为 `生成图表脚本.py` / `生成开题材料.py`。
2. **系统测试与部署材料（已整理）**：见 [`docs/系统测试与部署说明.md`](docs/系统测试与部署说明.md)，包含环境与 `.wslconfig` 内存限额、Docker/后端/前端启动步骤、35 组测试用例矩阵与实库结果、测试数据清理策略及已知限制。
3. **可选扩展（论文展望）**：发票号+发票代码复合查重与税局查验接口、附件 OCR 辅助核对、审批转办/委托、报表导出 Excel、部署 HTTPS 与操作审计日志、登录失败账号维度锁定、独立审计员角色等。
