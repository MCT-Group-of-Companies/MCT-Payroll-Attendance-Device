using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MCT.PayrollAttendance.Data;

/// <summary>Counts saves made by this app, so a page that is still open can tell its data is no longer current.</summary>
public static class DataChanges
{
    private static long _version;

    public static long Version => Interlocked.Read(ref _version);

    public static void Mark() => Interlocked.Increment(ref _version);

    private static int _loadFailures;

    /// <summary>Counts loads that failed, so a screen can keep what it shows instead of replacing it with nothing.</summary>
    public static int LoadFailures => Volatile.Read(ref _loadFailures);

    public static event Action? LoadFailed;

    /// <summary>The page that missed its data must load again on the next visit.</summary>
    public static void MarkLoadFailed()
    {
        Mark();
        Interlocked.Increment(ref _loadFailures);
        LoadFailed?.Invoke();
    }

    /// <summary>Inside a transaction, other connections only see the new data after the commit.</summary>
    internal sealed class CommitInterceptor : DbTransactionInterceptor
    {
        public static readonly CommitInterceptor Instance = new();

        public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => Mark();

        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            Mark();
            return Task.CompletedTask;
        }
    }
}
