namespace ApoSwitcher.UI;

/// <summary>Loads the embedded app icon at the size Windows wants for each place (window, tray).</summary>
internal static class AppIcon
{
    /// <exception cref="InvalidOperationException">The icon resource is missing from the build.</exception>
    public static Icon Get(Size size)
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("app.ico")
            ?? throw new InvalidOperationException("Embedded resource app.ico is missing.");
        return new Icon(stream, size);
    }
}
