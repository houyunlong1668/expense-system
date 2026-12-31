using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.Middleware;
using ExpenseApi.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

// 敏感配置：本地开发使用被 .gitignore 忽略的 appsettings.Local.json；环境变量优先级更高
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

// 统一模型校验失败的 400 响应为 ApiResult 格式，避免前端把 ProblemDetails 误判为“后端未启动”
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var messages = context.ModelState
            .Where(kv => kv.Value?.Errors.Count > 0)
            .SelectMany(kv => kv.Value!.Errors.Select(e =>
                !string.IsNullOrWhiteSpace(e.ErrorMessage)
                    ? e.ErrorMessage
                    : $"{kv.Key} 数据格式不正确"))
            .Distinct()
            .Take(3)
            .ToList();

        var message = messages.Count > 0 ? string.Join("；", messages) : "请求参数格式不正确";
        return new BadRequestObjectResult(ApiResult<object>.Fail(message, 400));
    };
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "财务报销管理系统 API",
        Version = "v1",
        Description = "基于 ASP.NET Core (.NET 10) + EF Core + Vue 3 的毕业设计接口文档"
    });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "输入登录接口获取的 Token（直接粘贴 token 字符串即可）"
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecuritySchemeReference("Bearer", document),
            new List<string>()
        }
    });
});

// EF Core + MySQL（Oracle 官方 MySql.EntityFrameworkCore Provider）
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "未配置数据库连接字符串：请创建 src/ExpenseApi/appsettings.Local.json（参考 README），或设置环境变量 ConnectionStrings__DefaultConnection。");
}

var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
{
    throw new InvalidOperationException(
        "Jwt:Key 未配置或长度不足 32 字节：请在 appsettings.Local.json 或环境变量 Jwt__Key 中配置。");
}

builder.Services.AddDbContext<AppDbContext>(options => options.UseMySQL(connectionString));

builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IClaimService, ClaimService>();
builder.Services.AddScoped<IApprovalService, ApprovalService>();
builder.Services.AddScoped<IFinanceService, FinanceService>();
builder.Services.AddScoped<IAttachmentService, AttachmentService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IBudgetService, BudgetService>();
builder.Services.AddScoped<IRuleAdminService, RuleAdminService>();
builder.Services.AddScoped<IUserAdminService, UserAdminService>();
builder.Services.AddScoped<ICategoryAdminService, CategoryAdminService>();
builder.Services.AddScoped<IStatsService, StatsService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddSingleton<IProgressEventBus, ProgressEventBus>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew = TimeSpan.FromMinutes(1)
        };
        options.Events = new JwtBearerEvents
        {
            // 每次请求实时校验用户状态与权限版本：停用、改角色或调部门后旧 Token 立即失效
            OnTokenValidated = async context =>
            {
                var idValue = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                if (!int.TryParse(idValue, out var userId))
                {
                    context.Fail("无效的登录凭证");
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var user = await db.Users.AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => new { u.IsActive, u.Role, u.DepartmentId, u.TokenVersion })
                    .FirstOrDefaultAsync();

                var tokenRole = context.Principal?.FindFirstValue(ClaimTypes.Role);
                var tokenDept = context.Principal?.FindFirstValue("departmentId");
                var tokenVersion = context.Principal?.FindFirstValue("tokenVersion");
                if (user == null || !user.IsActive ||
                    user.Role.ToString() != tokenRole ||
                    user.DepartmentId.ToString() != tokenDept ||
                    !int.TryParse(tokenVersion, out var version) ||
                    version != user.TokenVersion)
                {
                    context.Fail("账号已被停用、权限已变更或密码已重置，请重新登录");
                }
            }
        };
    });

builder.Services.AddAuthorization();

// 登录接口按客户端 IP 限流：每分钟最多 20 次尝试，降低暴力破解风险
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await context.HttpContext.Response.WriteAsync(
            JsonSerializer.Serialize(
                ApiResult<object>.Fail("登录尝试过于频繁，请稍后再试", 429),
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }),
            token);
    };
    options.AddPolicy("login", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy => policy
        .WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials());
});

// 部署在 Nginx 等反向代理之后时，信任 X-Forwarded-For / X-Forwarded-Proto，
// 使登录限流等按真实客户端 IP 计算（API 端口不对宿主机暴露，代理来源可信）。
var trustForwardedHeaders = builder.Configuration.GetValue<bool>("ReverseProxy:TrustForwardedHeaders");
if (trustForwardedHeaders)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        // 宿主机 Nginx -> 容器内 Nginx -> API，X-Forwarded-For 含两跳，取最左侧真实客户端 IP
        options.ForwardLimit = 2;
    });
}

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();

if (trustForwardedHeaders)
{
    app.UseForwardedHeaders();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// 开发环境启动时自动执行迁移并写入初始种子数据；
// 容器化生产环境通过 Database:AutoMigrate=true 在首次启动时执行（已有部门数据时种子自动跳过）
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Database:AutoMigrate"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await DbSeeder.SeedAsync(db);
}

app.UseCors("AllowFrontend");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// 健康检查：匿名访问，供反向代理/上线验证使用
app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    service = "ExpenseApi"
}));

app.Run();

// 供集成测试项目（WebApplicationFactory<Program>）访问
public partial class Program;
