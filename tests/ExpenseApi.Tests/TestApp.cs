using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySql.Data.MySqlClient;
using Xunit;

namespace ExpenseApi.Tests;

/// <summary>启动真实 API 宿主（Development 环境，自动迁移 + 种子），但连接独立的测试库。</summary>
public sealed class TestAppFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseContentRoot(FindApiProjectDir());
    }

    private static string FindApiProjectDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "ExpenseApi", "ExpenseApi.csproj")))
            dir = dir.Parent;

        return dir != null
            ? Path.Combine(dir.FullName, "src", "ExpenseApi")
            : throw new InvalidOperationException("无法定位 src/ExpenseApi 项目目录");
    }
}

[CollectionDefinition("api", DisableParallelization = true)]
public sealed class ApiCollection : ICollectionFixture<TestApp>
{
}

public sealed record ApiResponse<T>(HttpStatusCode Status, ApiResult<T>? Body) where T : class
{
    public int Code => (int)Status;
    public string Message => Body?.Message ?? string.Empty;
    public T Data => Body?.Data ?? throw new InvalidOperationException($"响应没有数据：HTTP {(int)Status} {Message}");
}

/// <summary>
/// 集成测试共享夹具：
/// 1. 每次运行重建独立测试库（库名必须以 _test 结尾），绝不触碰演示库 expense_db；
/// 2. 每个测试开始前把业务数据与种子基线恢复到初始状态；
/// 3. 缓存 8 个种子账号的 Token（避免触发登录限流）。
/// </summary>
public sealed class TestApp : IAsyncLifetime
{
    public const string DefaultTestConnection =
        "Server=127.0.0.1;Port=3306;Database=expense_db_test;Uid=root;Pwd=Expense@123456;CharSet=utf8mb4;";
    private const string TestJwtKey = "ExpenseApi-IntegrationTests-Only-Signing-Key-2026-0123456789";

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly Dictionary<string, string> _tokens = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Key, string? Value)> _savedEnv = [];
    private readonly string _uploadRoot = Path.Combine(Path.GetTempPath(), "expense-api-tests-" + Guid.NewGuid().ToString("N"));

    private List<UserBaseline> _users = [];
    private List<CategoryBaseline> _categories = [];
    private List<RuleBaseline> _rules = [];
    private List<int> _departmentIds = [];

    private HttpClient _client = null!;
    public HttpClient Client => _client;
    public TestAppFactory Factory { get; private set; } = null!;
    public Dictionary<string, int> CategoryIdsByCode { get; private set; } = new();

    public async Task InitializeAsync()
    {
        var connectionString = ResolveTestConnection();
        await RecreateDatabaseAsync(connectionString);

        SetEnv("ConnectionStrings__DefaultConnection", connectionString);
        SetEnv("Jwt__Key", TestJwtKey);
        SetEnv("FileStorage__UploadRoot", _uploadRoot);
        SetEnv("ASPNETCORE_ENVIRONMENT", "Development");

        Factory = new TestAppFactory();
        _client = Factory.CreateClient(); // 启动宿主：Development 下自动迁移并写入种子数据

        await CaptureBaselineAsync();
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (Factory != null) await Factory.DisposeAsync();

        foreach (var (key, value) in _savedEnv)
            Environment.SetEnvironmentVariable(key, value);

        try
        {
            if (Directory.Exists(_uploadRoot)) Directory.Delete(_uploadRoot, true);
        }
        catch
        {
            // 清理临时附件目录失败不影响测试结果
        }
    }

    private static string ResolveTestConnection()
    {
        var custom = Environment.GetEnvironmentVariable("EXPENSE_TEST_CONNECTION");
        var connectionString = string.IsNullOrWhiteSpace(custom) ? DefaultTestConnection : custom;
        var csb = new MySqlConnectionStringBuilder(connectionString);
        if (!csb.Database.EndsWith("_test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("集成测试只允许连接名称以 _test 结尾的独立测试数据库，禁止指向演示库 expense_db。");
        return connectionString;
    }

    private static async Task RecreateDatabaseAsync(string connectionString)
    {
        var csb = new MySqlConnectionStringBuilder(connectionString);
        var dbName = csb.Database;
        csb.Database = string.Empty;

        using var conn = new MySqlConnection(csb.ConnectionString);
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"DROP DATABASE IF EXISTS `{dbName}`; CREATE DATABASE `{dbName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;";
        await cmd.ExecuteNonQueryAsync();
    }

    private void SetEnv(string key, string value)
    {
        _savedEnv.Add((key, Environment.GetEnvironmentVariable(key)));
        Environment.SetEnvironmentVariable(key, value);
    }

    private async Task CaptureBaselineAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        _departmentIds = await db.Departments.AsNoTracking().OrderBy(d => d.Id).Select(d => d.Id).ToListAsync();
        _users = await db.Users.AsNoTracking().OrderBy(u => u.Id)
            .Select(u => new UserBaseline(u.Id, u.Username, u.PasswordHash, u.TokenVersion, u.RealName, u.Role, u.DepartmentId, u.IsActive))
            .ToListAsync();
        _categories = await db.ExpenseCategories.AsNoTracking().OrderBy(c => c.Id)
            .Select(c => new CategoryBaseline(c.Id, c.Code, c.Name, c.DefaultTaxRate, c.IsEnabled, c.SortOrder))
            .ToListAsync();

        var groups = await db.ApprovalRuleGroups.AsNoTracking().Include(g => g.Steps).OrderBy(g => g.Id).ToListAsync();
        _rules = groups.Select(g => new RuleBaseline(
            g.Name, g.MinAmount, g.MaxAmount, g.Priority, g.IsEnabled,
            g.Steps.OrderBy(s => s.StepNo).Select(s => new RuleStepBaseline(s.StepNo, s.ApproverRole)).ToList())).ToList();

        CategoryIdsByCode = _categories.ToDictionary(c => c.Code, c => c.Id);
    }

    /// <summary>清理本测试产生的业务数据并恢复种子基线（保留种子账号 ID，使缓存 Token 持续有效）。</summary>
    public async Task ResetAsync()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            await db.Notifications.ExecuteDeleteAsync();
            await db.ApprovalRecords.ExecuteDeleteAsync();
            await db.ClaimApprovalSteps.ExecuteDeleteAsync();
            await db.Attachments.ExecuteDeleteAsync();
            await db.ExpenseItems.ExecuteDeleteAsync();
            await db.ExpenseClaims.ExecuteDeleteAsync();

            var baselineUserIds = _users.Select(u => u.Id).ToList();
            await db.Users.Where(u => !baselineUserIds.Contains(u.Id)).ExecuteDeleteAsync();
            foreach (var u in await db.Users.ToListAsync())
            {
                var b = _users.Single(x => x.Id == u.Id);
                u.Username = b.Username;
                u.PasswordHash = b.PasswordHash;
                u.TokenVersion = b.TokenVersion;
                u.RealName = b.RealName;
                u.Role = b.Role;
                u.DepartmentId = b.DepartmentId;
                u.IsActive = b.IsActive;
            }

            var baselineCategoryIds = _categories.Select(c => c.Id).ToList();
            await db.ExpenseCategories.Where(c => !baselineCategoryIds.Contains(c.Id)).ExecuteDeleteAsync();
            foreach (var c in await db.ExpenseCategories.ToListAsync())
            {
                var b = _categories.Single(x => x.Id == c.Id);
                c.Code = b.Code;
                c.Name = b.Name;
                c.DefaultTaxRate = b.DefaultTaxRate;
                c.IsEnabled = b.IsEnabled;
                c.SortOrder = b.SortOrder;
            }

            await db.ApprovalRuleSteps.ExecuteDeleteAsync();
            await db.ApprovalRuleGroups.ExecuteDeleteAsync();
            await db.DepartmentBudgets.ExecuteDeleteAsync();
            await db.SaveChangesAsync();

            var now = DateTime.Now;
            var months = new[] { now.ToString("yyyy-MM"), now.AddMonths(1).ToString("yyyy-MM") };
            foreach (var month in months)
            {
                foreach (var deptId in _departmentIds)
                {
                    db.DepartmentBudgets.Add(new DepartmentBudget
                    {
                        DepartmentId = deptId,
                        BudgetMonth = month,
                        BudgetAmount = 50000m,
                        CreatedAt = now
                    });
                }
            }

            foreach (var rule in _rules)
            {
                var group = new ApprovalRuleGroup
                {
                    Name = rule.Name,
                    MinAmount = rule.MinAmount,
                    MaxAmount = rule.MaxAmount,
                    Priority = rule.Priority,
                    IsEnabled = rule.IsEnabled
                };
                foreach (var step in rule.Steps)
                    group.Steps.Add(new ApprovalRuleStep { StepNo = step.StepNo, ApproverRole = step.ApproverRole });
                db.ApprovalRuleGroups.Add(group);
            }

            await db.SaveChangesAsync();
        }

        if (Directory.Exists(_uploadRoot))
        {
            foreach (var entry in Directory.GetFileSystemEntries(_uploadRoot))
            {
                try
                {
                    if (Directory.Exists(entry)) Directory.Delete(entry, true);
                    else File.Delete(entry);
                }
                catch
                {
                    // 忽略被占用文件的清理失败
                }
            }
        }
    }

    /// <summary>获取（并缓存）种子账号的 JWT；非默认密码不缓存。</summary>
    public async Task<string> TokenAsync(string username, string password = "123456")
    {
        if (password == "123456" && _tokens.TryGetValue(username, out var cached))
            return cached;

        var res = await PostAsync<LoginResponse>("/api/auth/login", null, new { username, password });
        if (res.Status != HttpStatusCode.OK || res.Body?.Data?.Token is null)
            throw new InvalidOperationException($"测试账号登录失败：{username} -> HTTP {(int)res.Status} {res.Message}");

        if (password == "123456") _tokens[username] = res.Body.Data.Token;
        return res.Body.Data.Token;
    }

    public async Task<ApiResponse<T>> SendAsync<T>(HttpMethod method, string path, string? token, object? body = null)
        where T : class
    {
        using var req = new HttpRequestMessage(method, path);
        if (!string.IsNullOrWhiteSpace(token))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            req.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");

        using var res = await _client.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();

        ApiResult<T>? parsed = null;
        var mediaType = res.Content.Headers.ContentType?.MediaType ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(text) && mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                parsed = JsonSerializer.Deserialize<ApiResult<T>>(text, JsonOptions);
            }
            catch (JsonException)
            {
                // 非 ApiResult 结构的 JSON（理论上不会出现）按无响应体处理
            }
        }

        return new ApiResponse<T>(res.StatusCode, parsed);
    }

    public Task<ApiResponse<T>> GetAsync<T>(string path, string token) where T : class =>
        SendAsync<T>(HttpMethod.Get, path, token);

    public Task<ApiResponse<T>> PostAsync<T>(string path, string? token, object? body = null) where T : class =>
        SendAsync<T>(HttpMethod.Post, path, token, body);

    public Task<ApiResponse<T>> PutAsync<T>(string path, string token, object? body = null) where T : class =>
        SendAsync<T>(HttpMethod.Put, path, token, body);

    public Task<ApiResponse<T>> DeleteAsync<T>(string path, string token) where T : class =>
        SendAsync<T>(HttpMethod.Delete, path, token);

    public async Task<HttpResponseMessage> GetRawAsync(string path, string token)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(req);
    }

    /// <summary>直接访问测试库（断言数据库副作用或快照条数等）。</summary>
    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await action(db);
    }

    private sealed record UserBaseline(int Id, string Username, string PasswordHash, int TokenVersion, string RealName, UserRole Role, int DepartmentId, bool IsActive);
    private sealed record CategoryBaseline(int Id, string Code, string Name, decimal DefaultTaxRate, bool IsEnabled, int SortOrder);
    private sealed record RuleStepBaseline(int StepNo, UserRole ApproverRole);
    private sealed record RuleBaseline(string Name, decimal MinAmount, decimal? MaxAmount, int Priority, bool IsEnabled, List<RuleStepBaseline> Steps);
}
