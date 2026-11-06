namespace Server.Input;

/// <summary>
/// Remembers that a mouse button is being held down.
///
/// Holding is the one mouse action that outlives the message that starts it: the UI sends one
/// frame to press the button and another to release it, so something has to own the state in
/// between. It is the host's state, not a connection's - the physical button is either down or
/// it is not - hence a singleton, shared by the WebSocket channel and the HTTP routes.
///
/// It exists for three reasons: so the UI can show whether the button is locked in or released,
/// so a plain left click can be turned into a no-op while the button is already down (a click
/// then is meaningless, not an error), and so the host is never left with a button held down
/// after the remote goes away. The last one is why <see cref="ReleaseIfOwnedByAsync"/> exists
/// and why <see cref="Dispose"/> releases on shutdown: a left button stuck down makes the
/// machine nearly unusable, and there is no user at the host to unstick it.
/// </summary>
[RegisterImplementation(ServiceRegisterType.Singleton, typeof(MouseHoldService))]
public sealed class MouseHoldService : IDisposable
{
    private readonly IInputSimulator _input;

    /// <summary>
    /// Serialises hold/release. Two racing requests must not inject two downs, and the recorded
    /// state must only ever describe what was actually injected.
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Which button is down, and who pressed it. Swapped wholesale, never mutated.</summary>
    private sealed record Held(MouseButton? Button, object? Owner)
    {
        public static readonly Held None = new(null, null);
    }

    private Held _held = Held.None;

    public MouseHoldService(IInputSimulator input) => _input = input;

    /// <summary>Whether <paramref name="button"/> is currently held down.</summary>
    public bool IsHeld(MouseButton button) => Volatile.Read(ref _held).Button == button;

    /// <summary>The button currently held down, if any.</summary>
    public MouseButton? HeldButton => Volatile.Read(ref _held).Button;

    /// <summary>
    /// Presses <paramref name="button"/> down and records it. False means a button was already
    /// held, and nothing was injected - callers pass that on as the state, not as a failure.
    /// Exceptions from the input backend propagate with the state untouched, so the button is
    /// never reported as held when the press did not land.
    /// </summary>
    public async Task<bool> TryHoldAsync(MouseButton button, object? owner)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_held.Button is not null)
                return false;

            await _input.PressMouseButtonDownAsync(button).ConfigureAwait(false);
            Volatile.Write(ref _held, new Held(button, owner));
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Releases <paramref name="button"/>. False means it was not held. A release is always
    /// accepted, from any client, held by it or not: getting a stuck button back up matters more
    /// than ownership.
    /// </summary>
    public async Task<bool> TryReleaseAsync(MouseButton button)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_held.Button != button)
                return false;

            await _input.ReleaseMouseButtonAsync(button).ConfigureAwait(false);
            Volatile.Write(ref _held, Held.None);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Releases the held button if <paramref name="owner"/> is the one that pressed it. The
    /// socket calls this when it goes away, so closing the tab (or a phone losing wifi) cannot
    /// leave the host with the left button pressed forever. If the release itself fails the
    /// state is kept, so another client can still release it.
    /// </summary>
    public async Task ReleaseIfOwnedByAsync(object owner)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var held = _held;
            if (held.Button is not { } button || !ReferenceEquals(held.Owner, owner))
                return;

            try
            {
                await _input.ReleaseMouseButtonAsync(button).ConfigureAwait(false);
                Volatile.Write(ref _held, Held.None);
            }
            catch
            {
                // Best effort: the connection that could have reported this is already gone.
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Shutdown path: put the button back up if the server stops while it is held.</summary>
    public void Dispose()
    {
        var held = Volatile.Read(ref _held);
        if (held.Button is not { } button)
            return;

        Volatile.Write(ref _held, Held.None);
        try
        {
            // Blocking on purpose: the host is shutting down, and there is nobody to await on.
            _input.ReleaseMouseButtonAsync(button).GetAwaiter().GetResult();
        }
        catch
        {
            // Nothing left to report to.
        }
    }
}
