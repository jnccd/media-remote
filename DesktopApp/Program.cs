using Avalonia;

namespace DesktopApp;

internal static class Program
{
    /// <summary>
    /// The single-instance lock and the "show your window" signal, held for the whole process
    /// lifetime. Null in a copy that lost the lock (it exits before Avalonia starts).
    /// </summary>
    internal static SingleInstance? Instance { get; private set; }

    // Avalonia wants an entry point on an STA thread; a no-op on Linux, required
    // by the Win32 backend.
    [STAThread]
    public static int Main(string[] args)
    {
        using var instance = new SingleInstance();
        if (!instance.IsFirstInstance)
        {
            // Another copy already owns the server and the port. Starting a second server here
            // could only die on the port clash - and silently, since this app has no window of
            // its own - so instead ask the running copy to show its log window (the visible
            // answer to the click) and leave its server alone.
            instance.RequestShowWindow();
            return 0;
        }

        Instance = instance;
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Instance = null;
        }
    }

    // Referenced by name by the Avalonia tooling.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder
            .Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
