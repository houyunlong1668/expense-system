using MySql.Data.MySqlClient;

namespace ExpenseApi.Common;

public static class DbExceptionHelper
{
    /// <summary>判断是否为 MySQL 唯一键冲突（错误码 1062），沿 InnerException 链查找</summary>
    public static bool IsDuplicateKey(Exception? exception)
    {
        while (exception != null)
        {
            if (exception is MySqlException mysqlEx && mysqlEx.Number == 1062)
                return true;
            exception = exception.InnerException;
        }
        return false;
    }

    /// <summary>判断是否为 MySQL 死锁（1213）或锁等待超时（1205），沿 InnerException 链查找</summary>
    public static bool IsDeadlockOrLockTimeout(Exception? exception)
    {
        while (exception != null)
        {
            if (exception is MySqlException mysqlEx && (mysqlEx.Number == 1213 || mysqlEx.Number == 1205))
                return true;
            exception = exception.InnerException;
        }
        return false;
    }
}
