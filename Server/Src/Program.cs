using Server;
using Server.Endpoints;
using Server.Middleware;

var builder = WebApplication.CreateBuilder(args);

// Logging: console only, no Windows Event Log.
//
// The wrapper starts this process with no console attached (ServerProcess uses CreateNoWindow),
// and the host then adds an Event Log source on the assumption that it is running as a Windows
// service. Writing there needs elevation, so the first thing that goes wrong is replaced by
// "Cannot open log for source '.NET Runtime'" - as an *unhandled* exception while logging, which
// killed the process with 0xE0434352 and hid the real error (a port clash, for instance). The
// wrapper shows this process's stdout/stderr, and log4net (LoggerService) keeps the file log, so
// the console is the channel a human actually reads.
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole();

// Belt and braces: the host can re-add providers after CreateBuilder, and the Event Log one is
// the harmful case. Silencing it by provider (rather than removing it) holds wherever it is
// registered.
builder.Logging.AddFilter<Microsoft.Extensions.Logging.EventLog.EventLogLoggerProvider>(null, LogLevel.None);

builder.ConfigureWebhost();
builder.RegisterServices();

var app = builder.Build();
app.RegisterMiddleware();
app.ConfigureWebApp();
app.RegisterEndpoints();

try
{
    app.Run();
    return 0;
}
catch (IOException ex)
{
    // What a port clash looks like: "Failed to bind to address http://[::]:7779: address already
    // in use". That is an operational condition, not a bug, so report it in one line and exit
    // with a normal error code instead of dying as an unhandled exception (0xE0434352), which the
    // wrapper can only pass on as an opaque negative number.
    Console.Error.WriteLine($"media-control-server: could not start: {ex.Message}");
    return 1;
}