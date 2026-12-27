using ExpenseApi.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Middleware;

public class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (BusinessException ex)
        {
            context.Response.StatusCode = ex.Code >= 400 && ex.Code < 600 ? ex.Code : 400;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(JsonSerializer.Serialize(
                ApiResult<object>.Fail(ex.Message, ex.Code), JsonOptions));
        }
        catch (DbUpdateConcurrencyException ex)
        {
            logger.LogWarning(ex, "乐观并发冲突：{Method} {Path}", context.Request.Method, context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(JsonSerializer.Serialize(
                ApiResult<object>.Fail("单据或数据已被其他人处理，请刷新后重试", 409), JsonOptions));
        }
        catch (DbUpdateException ex) when (DbExceptionHelper.IsDuplicateKey(ex))
        {
            logger.LogWarning(ex, "数据库唯一约束冲突：{Method} {Path}", context.Request.Method, context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(JsonSerializer.Serialize(
                ApiResult<object>.Fail("存在重复数据或请勿重复提交（唯一性约束冲突）", 409), JsonOptions));
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            logger.LogWarning(ex, "数据库锁冲突：{Method} {Path}", context.Request.Method, context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(JsonSerializer.Serialize(
                ApiResult<object>.Fail("操作冲突，数据刚被其他请求处理，请刷新后重试", 409), JsonOptions));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "未处理的服务器异常");
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(JsonSerializer.Serialize(
                ApiResult<object>.Fail("服务器内部错误，请稍后重试", 500), JsonOptions));
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
}
