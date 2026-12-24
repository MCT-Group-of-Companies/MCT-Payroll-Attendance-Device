using Timer = System.Windows.Forms.Timer;

namespace MCT.PayrollAttendance.Services.Auth;

/// <summary>
/// Monitors desktop mouse and keyboard activity via WinForms <see cref="IMessageFilter"/>,
/// throttles DB session heartbeats to every 5 minutes, and enforces 2-hour inactivity logout
/// including wake-from-sleep expiration.
/// </summary>
public sealed class InactivitySessionMonitor : IMessageFilter, IDisposable
{
    internal const int WM_KEYDOWN = 0x0100;
    internal const int WM_MOUSEMOVE = 0x0200;
    internal const int WM_LBUTTONDOWN = 0x0201;
    internal const int WM_RBUTTONDOWN = 0x0204;
    internal const int WM_MOUSEWHEEL = 0x020A;

    private readonly IAuthenticationService _authService;
    private readonly Func<string?> _tokenProvider;
    private readonly TimeProvider _timeProvider;
    private readonly AuthSecurityOptions _options;
    private readonly Timer _pollTimer;

    private DateTimeOffset _lastInputUtc;
    private DateTimeOffset _lastHeartbeatUtc;
    private nint? _lastMouseLParam;
    private int _isTickRunning;
    private bool _isStarted;
    private bool _isExpired;
    private bool _disposed;

    public event EventHandler<string>? SessionExpired;

    public InactivitySessionMonitor(
        IAuthenticationService authService,
        Func<string?> tokenProvider,
        TimeProvider? timeProvider = null,
        AuthSecurityOptions? options = null)
    {
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _tokenProvider = tokenProvider ?? throw new ArgumentNullException(nameof(tokenProvider));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _options = options ?? new AuthSecurityOptions();

        DateTimeOffset now = _timeProvider.GetUtcNow();
        _lastInputUtc = now;
        _lastHeartbeatUtc = now;

        _pollTimer = new Timer
        {
            Interval = Math.Max(1000, (int)_options.InactivityPollInterval.TotalMilliseconds)
        };
        _pollTimer.Tick += async (_, _) => await EvaluateTickAsync();
    }

    public DateTimeOffset LastInputUtc => _lastInputUtc;

    public DateTimeOffset LastHeartbeatUtc => _lastHeartbeatUtc;

    public bool IsExpired => _isExpired;

    public void Start()
    {
        if (_disposed || _isStarted)
        {
            return;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        _lastInputUtc = now;
        _lastHeartbeatUtc = now;
        _isExpired = false;
        _isStarted = true;

        Application.AddMessageFilter(this);
        _pollTimer.Start();
    }

    public void Stop()
    {
        if (!_isStarted)
        {
            return;
        }

        _isStarted = false;
        _pollTimer.Stop();
        Application.RemoveMessageFilter(this);
    }

    public bool PreFilterMessage(ref Message m)
    {
        RecordUserInput(m.Msg, m.LParam);
        return false;
    }

    /// <summary>
    /// Evaluates a Win32 input message. Checks whether the inactivity window already elapsed
    /// BEFORE updating <see cref="LastInputUtc"/> so waking from sleep cannot bypass auto-logout.
    /// </summary>
    public bool RecordUserInput(int msg, nint lParam)
    {
        if (_disposed || _isExpired)
        {
            return false;
        }

        bool isTrackedInput = msg is WM_KEYDOWN or WM_MOUSEMOVE or WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MOUSEWHEEL;
        if (!isTrackedInput)
        {
            return false;
        }

        if (msg == WM_MOUSEMOVE)
        {
            if (_lastMouseLParam.HasValue && _lastMouseLParam.Value == lParam)
            {
                return false;
            }

            _lastMouseLParam = lParam;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        // Check expiration BEFORE updating _lastInputUtc to prevent wake-from-sleep bypass.
        if (now - _lastInputUtc >= _options.InactivityTimeout)
        {
            _ = EvaluateTickAsync();
            return false;
        }

        _lastInputUtc = now;
        return true;
    }

    /// <summary>
    /// Runs one inactivity and heartbeat evaluation tick with a reentrancy guard.
    /// </summary>
    public async Task EvaluateTickAsync(CancellationToken ct = default)
    {
        if (_disposed || _isExpired)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _isTickRunning, 1, 0) != 0)
        {
            return;
        }

        try
        {
            string? token = _tokenProvider();
            if (string.IsNullOrWhiteSpace(token))
            {
                return;
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();

            if (now - _lastInputUtc >= _options.InactivityTimeout)
            {
                _isExpired = true;
                Stop();

                try
                {
                    await _authService.LogoutAsync(token, isInactivityTimeout: true, ct);
                }
                catch
                {
                    // Still force local logout even if DB is temporarily unreachable.
                }

                SessionExpired?.Invoke(
                    this,
                    "Your session has expired after 2 hours of inactivity. Please sign in again.");
                return;
            }

            if (now - _lastHeartbeatUtc >= _options.HeartbeatInterval)
            {
                try
                {
                    SessionStatusResult status = await _authService.RefreshSessionAsync(token, ct);
                    if (status.IsActive)
                    {
                        _lastHeartbeatUtc = now;
                    }
                    else if (status.Reason is SessionStatusReason.Revoked
                             or SessionStatusReason.Expired
                             or SessionStatusReason.NotFound)
                    {
                        _isExpired = true;
                        Stop();

                        string reasonMessage = status.Reason == SessionStatusReason.Revoked
                            ? "Your session is no longer active. Please sign in again."
                            : "Your session has expired. Please sign in again.";

                        SessionExpired?.Invoke(this, reasonMessage);
                    }
                }
                catch
                {
                    // Tolerate transient DB errors on heartbeat; retry on the next 30-second tick.
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _isTickRunning, 0);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
        _pollTimer.Dispose();
    }
}
