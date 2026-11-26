namespace GOHShaderModdingSupportLauncher.ModSubscriptions;

internal sealed record LauncherProxySettings
{
    internal static LauncherProxySettings SystemProxy { get; } = new(WindowsProxyUsePolicy.UseWinInetProxy);
    internal static LauncherProxySettings Direct { get; } = new(WindowsProxyUsePolicy.DoNotUseProxy);
    internal static LauncherProxySettings Default => Direct;

    private LauncherProxySettings(WindowsProxyUsePolicy policy, Uri? address = null)
    {
        Policy = policy;
        Address = address;
    }

    internal WindowsProxyUsePolicy Policy { get; }
    internal Uri? Address { get; }

    internal string? BrowserArgument => Policy switch
    {
        WindowsProxyUsePolicy.DoNotUseProxy => "--no-proxy-server",
        WindowsProxyUsePolicy.UseCustomProxy => "--proxy-server=" + Address!.GetLeftPart(UriPartial.Authority),
        _ => null
    };

    internal static LauncherProxySettings? FromAddress(string? input)
    {
        string text = input?.Trim() ?? "";
        if (text.Length is 0 or > 512 || text.Any(char.IsWhiteSpace)) return null;
        if (!text.Contains("://", StringComparison.Ordinal)) text = "http://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp ||
            !uri.IsWellFormedOriginalString() || uri.Port <= 0) return null;
        // Check the original authority so URI normalization cannot hide a path or empty credentials.
        string authority = text["http://".Length..];
        if (authority.EndsWith('/')) authority = authority[..^1];
        if (authority.Length == 0 || authority.EndsWith(':') || authority.IndexOfAny(['/', '@', '?', '#', '%']) >= 0)
            return null;
        return new(WindowsProxyUsePolicy.UseCustomProxy, uri);
    }
}
