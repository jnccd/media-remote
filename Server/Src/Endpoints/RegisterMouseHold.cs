using Server.Input;

namespace Server.Endpoints;

/// <summary>
/// HTTP transport for holding the left mouse button down, alongside the WebSocket channel the UI
/// actually uses (RegisterInputSocket.cs, message type "hold").
///
/// The status codes say what happened, so a client never has to guess from a 200 whether the
/// button is down:
///   204 No Content - the state changed (pressed, or released).
///   409 Conflict   - it was already in the requested state, so nothing was injected. That is a
///                    normal outcome (a second press, a double tap), not a failure.
///   500            - the platform input backend refused the injection; the state is unchanged.
///
/// A release is always allowed, whoever holds the button, because a left button stuck down is a
/// host that cannot be used normally.
/// </summary>
public static class MouseHold
{
    public static void RegisterMouseHoldEndpoints(this WebApplication app)
    {
        app.MapPost("/mouse/left/hold", [CustomAuthorize] async (MouseHoldService mouse) =>
            // No owner: an HTTP caller has no connection whose loss could release the button, so
            // it must release it itself (or let another client do it).
            await mouse.TryHoldAsync(MouseButton.Left, owner: null)
                ? Results.NoContent()
                : Results.Conflict(new { button = "left", held = true }));

        app.MapPost("/mouse/left/release", [CustomAuthorize] async (MouseHoldService mouse) =>
            await mouse.TryReleaseAsync(MouseButton.Left)
                ? Results.NoContent()
                : Results.Conflict(new { button = "left", held = false }));
    }
}
