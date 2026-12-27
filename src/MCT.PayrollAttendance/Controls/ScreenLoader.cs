namespace MCT.PayrollAttendance.Controls;

/// <summary>Gets data for a page or popup after it opens, so the window never freezes while the database answers.</summary>
public static class ScreenLoader
{
    public const string LoadingText = "Loading...";

    private static int _pending;

    /// <summary>True while any screen is still waiting for its data.</summary>
    public static bool IsBusy => Volatile.Read(ref _pending) > 0;

    /// <summary>Call from the UI thread. The result is dropped when the user already closed the screen.</summary>
    public static async void Run<T>(Control screen, Func<Task<T>> load, Action<T> show) => await RunAsync(screen, load, show);

    /// <summary>Same, for a caller that needs to know when the data has arrived.</summary>
    public static async Task RunAsync<T>(Control screen, Func<Task<T>> load, Action<T> show)
    {
        Interlocked.Increment(ref _pending);
        try
        {
            T data = await load();
            if (!screen.IsDisposed)
            {
                show(data);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _pending);
        }
    }
}
