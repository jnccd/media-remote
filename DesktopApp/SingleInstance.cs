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

    private readonly Mutex? _mutex;
    private readonly EventWaitHandle? _showWindow;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Thread? _listener;
    private bool _disposed;

    public SingleInstance()
    {
        // Both objects are conveniences, not prerequisites: a restricted token (a sandboxed or
        // service-account process) can be denied the right to create named kernel objects at all,
        // and refusing to start because the "only one copy" nicety is unavailable would be a worse
        // bug than the duplicate instance it prevents. Each failure below turns its feature off and
        // leaves the app running.
        IsFirstInstance = true;

        try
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
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException or WaitHandleCannotBeOpenedException)
        {
            Console.Error.WriteLine(
                $"media-control-desktop: no single-instance lock ({ex.Message}); starting without it.");
            return;
        }

        // A named EventWaitHandle is only supported on Windows. On Unix the second-launch signal
        // is unavailable, so a redundant launch just exits without showing the window.
        //
        // On Windows the handle is opened before the IsFirstInstance check, not after: the copy
        // that *lost* the mutex is the one that calls RequestShowWindow, so it needs the handle
        // just as much as the owner does. Only the owner starts a listener below.
        if (OperatingSystem.IsWindows())
        {
            try
            {
                _showWindow = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException or WaitHandleCannotBeOpenedException)
            {
                Console.Error.WriteLine(
                    $"media-control-desktop: cannot signal a running copy ({ex.Message}); a second launch will not raise this window.");
                return;
            }
        }

        if (!IsFirstInstance)
            return;

        // Only the owning copy listens. A background thread, so the app never waits on it.
        if (_showWindow is not null)
        {
            _listener = new Thread(Listen) { IsBackground = true, Name = "show-window-listener" };
            _listener.Start();
        }
    }

    /// <summary>False means another copy already owns the app (and its server).</summary>
    public bool IsFirstInstance { get; private set; }

    /// <summary>Raised on the listener thread when another launch asked for the window.</summary>
    public event Action? ShowWindowRequested;

    /// <summary>Asks the running copy to show its window; used by the copy that is exiting.</summary>
    public void RequestShowWindow()
    {
        if (_showWindow is null)
        {
            // Unix: no cross-process signal available. On Windows this is the case only when the
            // event could not be opened above, and the redundant launch still exits quietly.
            return;
        }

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
        var showWindow = _showWindow;
        if (showWindow is null)
            return;

        var handles = new WaitHandle[] { showWindow, _stopping.Token.WaitHandle };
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
                _mutex?.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not ours to release (already abandoned by us); the handle still closes below.
            }
        }

        _mutex?.Dispose();
        _stopping.Dispose();
    }
}
