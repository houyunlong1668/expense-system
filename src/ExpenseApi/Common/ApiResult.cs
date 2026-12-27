namespace ExpenseApi.Common;

/// <summary>统一 API 响应包装：code = 200 表示业务成功</summary>
public record ApiResult<T>(int Code, string Message, T? Data)
{
    public static ApiResult<T> Ok(T? data, string message = "操作成功") => new(200, message, data);
    public static ApiResult<T> Fail(string message, int code = 400) => new(code, message, default);
}

public record ApiResult(int Code, string Message)
{
    public static ApiResult Ok(string message = "操作成功") => new(200, message);
}

public class BusinessException(string message, int code = 400) : Exception(message)
{
    public int Code { get; } = code;
}
