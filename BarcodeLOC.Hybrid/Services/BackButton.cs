namespace BarcodeLOC.Hybrid.Services;

/// <summary>
/// Lets the page close an open dialog when the Android back button is pressed, instead of the app closing.
/// </summary>
public sealed class BackButton
{
    private Func<bool>? handler;

    /// <summary>Sets the handler; it returns true when it used the press. Dispose the result to remove it.</summary>
    public IDisposable Register(Func<bool> onBack)
    {
        handler = onBack;
        return new Registration(this, onBack);
    }

    /// <summary>True if the press closed something, so the app should stay open.</summary>
    public bool TryHandle() => handler?.Invoke() ?? false;

    private sealed class Registration(BackButton owner, Func<bool> onBack) : IDisposable
    {
        public void Dispose()
        {
            if (owner.handler == onBack)
                owner.handler = null;
        }
    }
}
