using System.Net;

namespace GOHShaderModdingSupportLauncher.ModSubscriptions;

internal static class ModAnonymousTransport
{
    // Loaded once at startup so all clients and the verification window use the same route.
    internal static LauncherProxySettings ProxySettings { get; set; } = LauncherProxySettings.SystemProxy;

    // Use the native Windows HTTP backend consistently in the published application.
    // Keep cookies, credentials and redirects under the same restrictions as the adapters.
    internal static WinHttpHandler Create(bool compressedContent = true) => new()
    {
        CookieUsePolicy = CookieUsePolicy.IgnoreCookies,
        ServerCredentials = null,
        DefaultProxyCredentials = null,
        PreAuthenticate = false,
        AutomaticRedirection = false,
        AutomaticDecompression = compressedContent ? DecompressionMethods.GZip | DecompressionMethods.Deflate : DecompressionMethods.None,
        WindowsProxyUsePolicy = ProxySettings.Policy,
        Proxy = ProxySettings.Address is { } address ? new WebProxy(address) : null,
        SendTimeout = TimeSpan.FromSeconds(30),
        ReceiveHeadersTimeout = TimeSpan.FromSeconds(30),
        ReceiveDataTimeout = TimeSpan.FromSeconds(30)
    };
}
