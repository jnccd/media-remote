namespace Server.Endpoints;

public static class Endpoints
{
    public static void RegisterEndpoints(this WebApplication app)
    {
        app.RegisterFrontendStaticFiles();
        app.RegisterMediaControlEndpoints();
        app.RegisterMouseHoldEndpoints();
        app.RegisterInputSocketEndpoint();
        app.MapControllers();
    }
}
