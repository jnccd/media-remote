using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopApp;

internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\media-control-desktop.single-instance";
    private const string ShowWindowEventName = @"Local\media-control-desktop.show-window";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _showWindow;   // null on Unix
    private readonly CancellationTokenSource _stopping = new();
    private readonly Thread? _listener;
    private bool _disposed;

    public SingleInstance()
    {
        _mutex = new Mutex(initiallyOwned: false, MutexName);

        // WaitOne(0) instead of the initiallyOwned constructor flag, because a previous owner
        // that was killed leaves the mutex abandoned - and taking it over is exactly right then.
        try
        {
            IsFirstInstance = _mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            IsFirstInstance = true;
        }

        if (!IsFirstInstance)
            return;

        // Named EventWaitHandle is only supported on Windows. On Unix the second-launch
        // signal is unavailable, so a redundant launch just exits without showing the window.
        if (OperatingSystem.IsWindows())
        {
            _showWindow = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);

            // Only the owning copy listens. A background thread, so the app never waits on it.
            _listener = new Thread(Listen) { IsBackground = true, Name = "show-window-listener" };
            _listener.Start();
        }
    }

    public bool IsFirstInstance { get; private set; }

    public event Action? ShowWindowRequested;

    public void RequestShowWindow()
    {
        if (_showWindow is null)
        {
            // Unix: no cross-process signal available. The redundant launch just exits.
            // (On Windows this still raises the running copy's log window.)
            return;
        }

        try
        {
            _showWindow.Set();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"media-control-desktop: could not signal the running instance: {ex.Message}");
        }
    }

    private void Listen()
    {
        var handles = new[] { _showWindow!, _stopping.Token.WaitHandle };
        while (!_stopping.IsCancellationRequested)
        {
            if (WaitHandle.WaitAny(handles) != 0)
                return;

            ShowWindowRequested?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _stopping.Cancel();
        _listener?.Join(TimeSpan.FromSeconds(1));
        _showWindow?.Dispose();

        if (IsFirstInstance)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not ours to release (already abandoned by us); the handle still closes below.
            }
        }

        _mutex.Dispose();
        _stopping.Dispose();
    }
}