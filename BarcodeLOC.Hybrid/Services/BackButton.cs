namespace BarcodeLOC.Hybrid.Services;

/// <summary>
/// Lets the page close what is open (a dialog, the update panel) when the Android back button is pressed,
/// instead of the app closing. The most recently registered handler is asked first.
/// </summary>
public sealed class BackButton
{
    private readonly List<Func<bool>> handlers = [];

    /// <summary>Adds a handler; it returns true when it used the press. Dispose the result to remove it.</summary>
    public IDisposable Register(Func<bool> onBack)
    {
        lock (handlers) handlers.Add(onBack);
        return new Registration(this, onBack);
    }

    /// <summary>True if the press closed something, so the app should stay open.</summary>
    public bool TryHandle()
    {
        Func<bool>[] current;
        lock (handlers) current = [.. handlers];
        for (int i = current.Length - 1; i >= 0; i--)
            if (current[i]())
                return true;
        return false;
    }

    private sealed class Registration(BackButton owner, Func<bool> onBack) : IDisposable
    {
        public void Dispose()
        {
            lock (owner.handlers) owner.handlers.Remove(onBack);
        }
    }
}
