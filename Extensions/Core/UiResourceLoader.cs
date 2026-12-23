namespace TSKHook;

/// <summary>Load just one valid resource per channel. During startup only, try the
/// installed channel and then the bundled copy if the preferred one is broken.</summary>
public static class UiResourceLoader
{
    public static T Select<T>(Func<T> preview, Func<T> installed, Func<T> bundled,
        bool startup, Action<Exception> skipped) where T : class
    {
        if (preview != null)
        {
            try { return preview(); }
            catch (Exception e) when (startup) { skipped(e); }
        }
        try
        {
            var value = installed();
            if (value != null) return value;
        }
        catch (Exception e) when (startup) { skipped(e); }
        return bundled();
    }
}
