using System.Security.Claims;
using System.Text.Json;
using ExpenseApi.Common;
using ExpenseApi.DTOs;
using ExpenseApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseApi.Controllers;

[ApiController]
[Route("api/dashboard")]
[Authorize]
public class DashboardController(IDashboardService dashboardService, IProgressEventBus progressEvents) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>角色化报销进度看板快照（按当前用户角色自动裁剪数据范围与提示）</summary>
    [HttpGet("overview")]
    public async Task<ActionResult<ApiResult<DashboardOverviewDto>>> Overview()
    {
        var result = await dashboardService.GetOverviewAsync(CurrentUserId);
        return Ok(ApiResult<DashboardOverviewDto>.Ok(result));
    }

    /// <summary>
    /// SSE 实时刷新流：工作流写操作成功后推送 event: refresh，通知在线看板/消息铃铛重新拉取最新数据。
    /// 每 15 秒发送注释心跳保活；单订阅者只保留最新信号，避免高并发事件堆积。
    /// </summary>
    [HttpGet("stream")]
    public async Task Stream()
    {
        var ct = HttpContext.RequestAborted;
        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache, no-transform";
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        var reader = progressEvents.Subscribe(out var subscription);
        using (subscription)
        {
            try
            {
                await Response.WriteAsync("retry: 3000\n\n", ct);
                await Response.WriteAsync("event: refresh\ndata: {\"type\":\"connected\"}\n\n", ct);
                await Response.Body.FlushAsync(ct);

                while (!ct.IsCancellationRequested)
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var waitTask = reader.WaitToReadAsync(linked.Token).AsTask();
                    var delayTask = Task.Delay(TimeSpan.FromSeconds(15), linked.Token);
                    var completed = await Task.WhenAny(waitTask, delayTask);

                    if (completed == waitTask)
                    {
                        if (!await waitTask) break;
                        ProgressEvent? latest = null;
                        while (reader.TryRead(out var evt)) latest = evt;
                        var json = JsonSerializer.Serialize(new
                        {
                            type = latest?.Type ?? "refresh",
                            claimId = latest?.ClaimId,
                            at = DateTime.Now
                        });
                        await Response.WriteAsync($"event: refresh\ndata: {json}\n\n", ct);
                    }
                    else
                    {
                        await Response.WriteAsync($": ping {DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\n\n", ct);
                    }

                    await Response.Body.FlushAsync(ct);
                    linked.Cancel();
                }
            }
            catch (OperationCanceledException)
            {
                // 浏览器关闭/刷新页面或退出登录，连接正常结束
            }
        }
    }
}
