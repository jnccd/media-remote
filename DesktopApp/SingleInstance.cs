using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopApp;

/// <summary>
/// One wrapper per logged-in desktop, plus a way for a redundant launch to do something visible.
///
/// The wrapper exists to own the server, and the server owns a port, so a second copy can only
/// ever be a wrapper whose server dies with "address already in use". Because the wrapper runs
/// windowless (MediaRemote.bat starts it hidden), that failure is entirely silent: the click
/// produces nothing on screen and just another tray icon whose server is dead. So a second
/// launch starts nothing - it asks the running copy to show its log window, which is the visible
/// answer to the click, and exits.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    // "Local\" scope: one instance per logged-in desktop, which is what a per-session autostart
    // means. Two users on one machine each get their own copy and would still compete for the
    // port; resolving that is not this class's job.
    private const string MutexName = @"Local\media-control-desktop.single-instance";
    private const string ShowWindowEventName = @"Local\media-control-desktop.show-window";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showWindow;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Thread? _listener;
    private bool _disposed;

    public SingleInstance()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ||
            RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            // Named EventWaitHandle is not supported on Unix-like systems.
            // Single-instance enforcement is disabled on these platforms.
            return;
        }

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

        _showWindow = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);

        if (!IsFirstInstance)
            return;

        // Only the owning copy listens. A background thread, so the app never waits on it.
        _listener = new Thread(Listen) { IsBackground = true, Name = "show-window-listener" };
        _listener.Start();
    }

    /// <summary>False means another copy already owns the app (and its server).</summary>
    public bool IsFirstInstance { get; private set; }

    /// <summary>Raised on the listener thread when another launch asked for the window.</summary>
    public event Action? ShowWindowRequested;

    /// <summary>Asks the running copy to show its window; used by the copy that is exiting.</summary>
    public void RequestShowWindow()
    {
        try
        {
            _showWindow.Set();
        }
        catch (Exception ex)
        {
            // Nothing useful left to do - the other copy cannot be told, so this launch is a
            // no-op. Reporting beats swallowing, in case it ever needs diagnosing.
            Console.Error.WriteLine($"media-control-desktop: could not signal the running instance: {ex.Message}");
        }
    }

    private void Listen()
    {
        var handles = new[] { _showWindow, _stopping.Token.WaitHandle };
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
        _showWindow.Dispose();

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
