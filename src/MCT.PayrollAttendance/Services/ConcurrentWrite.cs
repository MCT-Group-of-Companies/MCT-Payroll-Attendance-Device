namespace MCT.PayrollAttendance.Services;

/// <summary>Turns "someone else changed this at the same time" into a normal failure. The transaction has already undone everything.</summary>
internal static class ConcurrentWrite
{
    public const string Message = "Someone else made a change at the same time. Nothing was saved. Reload and try again.";

    public static async Task<ServiceResult<T>> RunAsync<T>(Func<Task<ServiceResult<T>>> write, string message = Message)
    {
        try
        {
            return await write();
        }
        catch (Exception ex) when (IsConflict(ex))
        {
            return ServiceResult<T>.Fail(ServiceErrorCode.Conflict, message);
        }
    }

    public static bool IsConflict(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
        {
            // Serialization failure, deadlock, the same row added twice, or a row that was removed while being used.
            if (ex is Npgsql.PostgresException { SqlState: "40001" or "40P01" or "23505" or "23503" })
            {
                return true;
            }
        }
        return false;
    }
}
