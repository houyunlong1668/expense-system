# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 项目概览

基于 Web 的财务报销管理系统（毕业设计）：ASP.NET Core Web API (.NET 10) + EF Core (`MySql.EntityFrameworkCore`) + MySQL 8（Docker）+ JWT，前端 Vue 3 + TypeScript + Vite + Element Plus + Pinia + ECharts。代码注释、接口错误信息、文档和界面文案均为简体中文。

- `README.md`：完整环境说明、已实现功能清单、实库验证记录与踩坑备注（修改前先读它相关段落）。
- `docs/业务流程规则定稿.md`：状态机 / 审批快照 / 预算 / 发票查重 / 审计 / 看板口径的**唯一业务基准**，改流程规则必须同步更新此文档。
- `docs/系统测试与部署说明.md`、`docs/手工测试用例清单.md`：部署与 67 条手工验收用例。

## 常用命令

```bash
# 数据库（仓库根目录执行；本机 Docker 守护进程运行在 WSL 里，context 为 wsl）
docker compose up -d            # MySQL 8 容器 expense-mysql，127.0.0.1:3306，库 expense_db
docker compose ps               # STATUS 为 healthy 即可

# 后端（http://localhost:5083，Swagger /swagger）
cd src/ExpenseApi
dotnet run                      # launchSettings 默认 Development，自动 MigrateAsync + 种子数据
cd ../.. && dotnet build ExpenseSystem.slnx --nologo

# EF Core 迁移（在 src/ExpenseApi 下执行；改了实体必须生成新迁移并手动同步 migrations-init.sql）
dotnet ef database update
dotnet ef migrations add <Name>

# 前端（http://localhost:5173，Vite 将 /api 代理到 5083）
cd web/expense-web
npm install
npm run dev
npm run build                   # vue-tsc -b && vite build，类型检查 + 构建（无 lint 命令）
npm test                        # Vitest 单元测试（vitest run --pool=vmThreads）

# 自动化测试（需 MySQL 容器已启动）
dotnet test tests/ExpenseApi.Tests/ExpenseApi.Tests.csproj
# 后端集成测试：xUnit + WebApplicationFactory + 真实 MySQL 8，每次运行重建独立测试库 expense_db_test

# 只读冒烟检查（后端与数据库已启动时；不写业务数据，覆盖登录、权限与数据隔离）
pwsh -NoProfile -ExecutionPolicy Bypass -File tests/smoke-readonly.ps1
# 可选：-BaseUrl http://localhost:5083；演示密码用环境变量 EXPENSE_DEMO_PASSWORD 覆盖
```

- 自动化测试分布：`tests/ExpenseApi.Tests/` 为后端集成测试（25 条，覆盖认证/权限隔离/草稿/审批链/驳回撤回重提/财务拒绝/并发/预算/发票/附件/稽核/统计/管理后台/看板/调岗归属/税率精度/重置密码令牌失效）；前端 `src/utils/format.spec.ts` 为 Vitest 单测（税额舍入与日期格式）。CI 见 `.github/workflows/ci.yml`。
- 后端测试库安全护栏：连接串库名必须以 `_test` 结尾（默认 `expense_db_test`，可用 `EXPENSE_TEST_CONNECTION` 覆盖），代码会拒绝指向演示库 `expense_db`；每次运行 `DROP/CREATE` 测试库并重新迁移+种子，每个用例前 `TestApp.ResetAsync()` 恢复基线（保留种子账号 ID 以复用缓存 Token）。新增集成测试：继承 `IntegrationTestBase`、加 `[Collection("api")]`，使用 `CreateDraftAsync/SubmitAsync/ReviewAsync/CompleteSmallClaimAsync` 等辅助方法。
- 不要用写库测试污染演示库 `expense_db`；只读自检用 `tests/smoke-readonly.ps1`，人工接口验证可用 Swagger 或 `src/ExpenseApi/ExpenseApi.http`。
- `Program.cs` 末尾的 `public partial class Program;` 仅供集成测试 `WebApplicationFactory<Program>` 使用，不要删除。
- 冒烟脚本会发起 10 次登录，一分钟内连续运行可能触发登录限流 429。
- 真实写库测试会改动演示数据；库内现有单据是答辩/论文截图基线，测试单据须使用独立标题前缀并在结束后按 `docs/系统测试与部署说明.md` 的清理顺序删除，除按前缀清理测试数据外不要清空现有业务数据与种子基线。

## 配置与运行前提

- `appsettings.json` 不含敏感值；本地用被 `.gitignore` 忽略的 `src/ExpenseApi/appsettings.Local.json`（连接串 + `Jwt:Key`，密钥须 ≥32 字节）或环境变量 `ConnectionStrings__DefaultConnection`、`Jwt__Key`。缺失时 `Program.cs` 启动即抛明确异常。
- `global.json` 锁定 .NET SDK `10.0.201`。MySQL 驱动是 Oracle 官方 `MySql.EntityFrameworkCore`（不是 Pomelo）。
- 仅 `Development` 环境执行 `DbSeeder.SeedAsync`；容器化生产环境通过配置 `Database__AutoMigrate=true` 在启动时执行迁移并写入种子（见 `Program.cs`，已有部门数据时种子自动跳过）。种子数据：4 部门、8 个演示账号统一密码 `123456`、6 科目、3 档审批规则 `[0,1000)/[1000,10000)/[10000,+∞)`、当月与下月每部门 50000 预算。
- 生产部署文件：`src/ExpenseApi/Dockerfile`、`docker-compose.prod.yml`、`.dockerignore`、`.env.example`、`web/expense-web/nginx.conf`（容器内网关）、`web/expense-web/nginx.host.conf`（宿主机 TLS Nginx 参考）、`deploy/`（备份与 cron 脚本）、`.github/workflows/release-deploy.yml`（GitHub Release 自动部署）；服务器部署说明与架构见 `docs/部署上线说明.md`。线上入口 `https://www.ikonwmyself.online`（`api` 子域同样可用），宿主机 Nginx（`/etc/nginx/conf.d/expense-system.conf`，Let's Encrypt 证书自动续期）反向代理到 `127.0.0.1:8080` 的 `expense-web` 容器。生产环境设置 `ReverseProxy__TrustForwardedHeaders=true`，`Program.cs` 信任代理的 `X-Forwarded-For/Proto`（`ForwardLimit=2`）；另有匿名健康检查 `GET /api/health`。
- 开发时保持一个 WSL 终端驻留；WSL 无进程会自动关机导致 Docker 断连，不要写循环重启 WSL 的脚本。

## 后端架构（`src/ExpenseApi`）

请求链路：`Program.cs`（JWT、限流、CORS、全局异常中间件、模型校验 400 包装）→ Controller → Service → `AppDbContext`。

- **Controller 保持很薄**：从 `ClaimTypes.NameIdentifier` 取 userId，调 Service，成功后调用 `IProgressEventBus.Publish(type, claimId)`；权限判断与业务规则都在 Service 层。控制器按领域拆成 `Controllers.cs`、`WorkflowControllers.cs`、`AdminControllers.cs`、`AuditController.cs`、`BudgetController.cs`、`DashboardController.cs`、`StatsController.cs`。
- **Service 按领域合并多类文件**：`ClaimService`（草稿/详情/修改/删除/作废/提交/撤回/发票预检）、`ApprovalService`、`FinanceService`、`AttachmentService`、`BudgetService`、`AuditService`、`AdminServices`（规则/用户/科目）、`StatsService`、`DashboardService`、`NotificationService`、`AuthService`。`WorkflowShared.cs` 放共用口径：`ClaimAccess.CanView`、`ClaimSummaryMapping`、`WorkflowNotify.GetEligibleApproverIdsAsync/AddNotifications`。
- **统一响应**：成功一律 HTTP 200 + `ApiResult<T> { code: 200, message, data }`；失败抛 `BusinessException(message, code)`，`ExceptionHandlingMiddleware` 以相同 HTTP 状态码输出同结构 `ApiResult`。`DbUpdateConcurrencyException`、MySQL 1062 唯一键、1213 死锁/1205 锁超时统一映射 409（控制器/服务内也通常捕获并转成更具体的 409 文案）。枚举通过 `JsonStringEnumConverter` 序列化为字符串（前端比较 `'PendingApproval'` 这类名称）。
- **JWT 实时校验**：`OnTokenValidated` 每次请求查库比对 `IsActive/Role/DepartmentId/TokenVersion`，停用/改角色/调岗/重置密码后旧 Token 立即 401（`ResetPasswordAsync` 必须 `TokenVersion++`）。Asp.NET 的 `[Authorize]` 只做登录校验，业务角色（尤其是“当前审批节点角色”）必须在 Service 层按快照动态判断。
- **DTO**：`DTOs/*.cs` 均为 positional record。验证特性必须写 `[param: Required(...)]` 等，写 `[property:]` 会在运行期 500。
- **数据模型**：12 张表，`Data/AppDbContext.cs` 全局金额 `DECIMAL(18,2)`、税率 `DECIMAL(5,4)`；`User.Role`、`Claim.Status`、`ApproverRole`、`Action`、`NodeStatus` 以字符串落库；外键删除策略 Restrict/Cascade 有意区分（`ApprovalRecords` 为 Restrict，所以只有 `Draft` 可物理删除）。`migrations-init.sql` 是离线导出的 DDL 核对文件，需与迁移同步。

### 工作流核心不变量（改动前必读 `docs/业务流程规则定稿.md`）

- **8 状态机**（`Models/Enums.cs` 的 `ClaimStatus`）：`Draft`、`PendingApproval`、`PendingPayment`、`Completed`、`Rejected`、`Withdrawn`、`Cancelled`、`AuditRejected`。占用预算/发票、可编辑、可重提的状态集合集中在 `ClaimStatusSets`；在 EF LINQ 查询里请写显式 `==`/`||`（不要用静态数组 `Contains`），以保持 SQL 翻译稳定。
- **审批链快照**：`ClaimApprovalSteps`（实例，`(ClaimId, Round, StepNo)` 唯一）与 `ApprovalRuleGroups/Steps`（管理员维护的模板）彻底分离。提交/重提时匹配 `[MinAmount, MaxAmount)` 启用规则（`Priority`、`Id` 升序），步骤号连续重排 1..N，并预检每级有可用审批人；模板修改/删除不影响历史单据。`ApprovalRecords` 是不可变审计流水，同样有 `(ClaimId, Round, StepNo)` 唯一索引。
- **主表状态字段**：`CurrentStep`、`CurrentRound`、`CurrentApproverRole`、`BudgetMonth`（每次提交锁定为提交当月，跨月重提刷新）、`RuleGroupId`（仅追溯，无 FK）、`Version`。
- **部门归属同步**：修改可编辑单据与提交/重提时，单据 `DepartmentId` 必须同步为申请人当前所属部门（管理员调岗后预算校验/占用、审批人预检、通知与主管审批统一按该部门，禁止混用 `user.DepartmentId` 与旧 `claim.DepartmentId`）。
- **预算不存冗余已用字段**：`used = SUM(TotalAmount) WHERE DepartmentId + BudgetMonth + Status ∈ {PendingApproval, PendingPayment, Completed}`；驳回/撤回/稽核驳回自动释放。部门未设预算或超额时提交硬拦截；预算下调不得低于当月已用。
- **发票号**：统一 `Trim().ToUpperInvariant()`；本单内查重、跨单在提交时按 `InvoiceOccupying`（含 `AuditRejected`，不含草稿/驳回/撤回/作废）强校验。税额与总额一律服务端重算：单行税率先按 `DECIMAL(5,4)` 舍入到 4 位小数，再逐行 `Round(Amount - Amount/(1+TaxRate), 2, AwayFromZero)` 后求和（前端预览须同步，见 `web/expense-web/src/utils/format.ts` 的整数分算法）。
- **自审回避**：排除申请人本人后必须有可用审批人；`Admin` 不能建/改/删业务报销；`DeptManager` 只能审本部门；`Finance` 在存在其他启用财务时不能复核/打款本人单据（单一财务演示环境例外）；本人单据不进入本人稽核列表。
- **通知同事务**：用 `WorkflowNotify.AddNotifications` 往当前 `DbContext` 暂存，由调用方随业务变更一起 `SaveChangesAsync`，不要单独保存。

### 并发与事务约定

- `ExpenseClaim.Version` 是 EF 乐观并发令牌，**业务层每次改动单据（含修改、提交、审批、撤回、打款、驳回打款、稽核、附件上传/删除）都手动 `Version++`**；接口请求携带客户端 `Version` 做比对，不一致返回 409。
- 所有涉及单据状态流转的写操作在显式事务内执行，**固定加锁顺序：先 `SELECT * FROM ExpenseClaims WHERE Id = {claimId} FOR UPDATE` 锁主表行，再读写节点/记录/通知等子表**（`FromSqlInterpolated` 是既有写法）。提交审批额外通过 `LockMonthlyBudgetsAsync` 按 `ORDER BY Id FOR UPDATE` 锁当月全部预算行；预算维护固定“先 `Departments` 行、再 `DepartmentBudgets` 行”。破坏锁顺序会引入死锁。
- 唯一索引冲突兜底、并发审批/打款/稽核/附件写入必须返回 400/409 而非 500，新增流程请沿用 `ApprovalService` / `FinanceService` / `AuditService` 的 try-catch 写法。

### 实时推送与附件

- `ProgressEventBus` 是单例内存事件总线：每个 SSE 订阅者一个容量 1（`DropOldest`）通道；`DashboardController.Stream` 输出 `retry: 3000` + `event: refresh`（首帧 `type=connected`）+ 15 秒心跳注释。只有 Controller 层在 Service 成功后 `Publish("claim"/"approval"/"payment"/"reject-payment"/"audit"/"notifications")`。
- 附件存于内容根目录 `uploads/yyyyMM/GUID.ext`（gitignored），DB 存元数据；仅 `Editable` 状态可上传/删除，白名单扩展名 + 魔数校验 + ≤5MB + 每单 20 个上限；删除草稿时同时清理磁盘文件；下载走鉴权接口，不暴露物理路径。附件操作也参与 `Version` 并发控制。

## 前端架构（`web/expense-web/src`）

- `types/api.ts` 集中声明全部接口类型；后端枚举是字符串，直接与 `ClaimSummary.status` 等比较字符串值。
- `utils/request.ts`：axios 实例 `baseURL: '/api'`，从 `localStorage['expense_token']` 注入 Bearer；响应拦截器解包 `ApiResult`（`code!==200` 弹 `ElMessage` 并 reject），401 清 token 跳登录，403/网络错误统一提示后端 `message`；文件流响应（Blob）无 `code` 字段直接放行。
- `stores/user.ts`（Pinia）存 token 与 `userInfo`；路由 `router/index.ts` 用 `meta.roles` 做角色守卫，`MainLayout.vue` 菜单按角色过滤。业务角色是 `Employee/DeptManager/Finance/Leader`，`Admin` 仅可查看详情/看板/后台/稽核/统计。
- 实时刷新：`utils/realtime.ts` 在**同一标签页共享一条 SSE 连接**（`subscribeRealtime` 引用计数、指数退避重连、401/403 停止、`triggerLocalRefresh`），`DashboardView` 与消息铃铛共同订阅；另有 30 秒兜底轮询与窗口聚焦刷新。
- 新建/修改复用 `components/ClaimForm.vue`；金额/日期工具在 `utils/format.ts`（默认日期用本地 `formatLocalDate`，不要用 `toISOString`；税额用整数分逐行舍入），其口径由 `utils/format.spec.ts` 覆盖；`utils/usePagination.ts` 做前端分页；统计页 ECharts 按需注册以控制 chunk 体积。
- `npm test` 固定使用 `--pool=vmThreads`：本机 Windows + Node 26 下 Vitest 默认 pool 会在收集用例时报 `Cannot read properties of undefined (reading 'config')`，不要改回默认 pool。
- **响应式适配约定**：`utils/useIsMobile.ts` 默认断点 **992px**，与 `MainLayout` 抽屉断点一致；`≤992px` 表格页必须用 `v-if="isMobile"` 提供卡片列表（复用 `global.css` 的 `.mobile-card*` 工具类或 `components/ClaimSummaryCard.vue`），`v-else` 保留桌面 `el-table`。移动端左侧菜单由 `MainLayout` 的底部导航栏替代：主入口按角色配置在 `utils/mobileNav.ts`（3~4 项），其余菜单通过「更多」打开完整侧边抽屉；新增菜单/页面需同步 `MOBILE_PRIMARY_PATHS`/`MOBILE_SHORT_LABELS`。`global.css` 已统一设置 `.el-dialog { max-width: calc(100vw - 24px); }`；含表单的弹窗用 `:label-position="isMobile ? 'top' : 'right'"`。新增页面请同步更新 `docs/移动端适配说明.md` 的覆盖矩阵。
- 页面均在 `views/` 下按领域分目录（`claims/`、`approval/`、`finance/`、`audit/`、`admin/`、`stats`、`dashboard`）。

## 修改时的注意事项

- 改实体后：`dotnet ef migrations add <Name>` → `dotnet ef database update` → 同步 `migrations-init.sql`。MySQL 外键依赖列上的索引：涉及删改索引的迁移要手动改为**先建新索引再删旧索引**（参考 `HardenWorkflowFoundation`），且 MySQL DDL 不可回滚，失败需检查半执行状态。
- 重新编译前如后端在运行，先停掉占用 `bin/Debug/net10.0/ExpenseApi.dll` 的进程。Swashbuckle 10.x 使用 `Microsoft.OpenApi` 2.x 命名空间。
- 修改业务规则时同时更新代码、`docs/业务流程规则定稿.md`（以及涉及口径的 README 段落）；不要只改一个模块造成统计/预算/看板/查重口径漂移。
- 仓库位于毕设工作区 `f:\毕业设计\expense-system`，`../毕业论文`、`../开题报告材料包` 是导出的论文与开题材料，由脚本生成，不在本仓库内。
