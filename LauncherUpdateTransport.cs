using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

// Only direct HTTPS connections to the launcher's official update hosts use the alternate handshake.
internal sealed class LauncherUpdateTransport(bool compressed, Func<bool> enabled)
    : DelegatingHandler(ModAnonymousTransport.Create(compressed))
{
    private readonly HttpMessageInvoker direct = CreateDirect(compressed);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        enabled() && request.RequestUri is { } uri && IsUpdateHost(uri) && IsDirect(uri)
            ? direct.SendAsync(request, token) : base.SendAsync(request, token);

    private static bool IsUpdateHost(Uri uri) => (AnonymousModHttpClient.IsPublicHttps(uri) && uri.IdnHost == "api.github.com") ||
        GitHubLauncherUpdateClient.IsDownloadHost(uri);

    internal static bool IsDirect(Uri uri)
    {
        var proxy = ModAnonymousTransport.ProxySettings;
        if (proxy == LauncherProxySettings.Direct) return true;
        if (proxy != LauncherProxySettings.SystemProxy) return false;
        // WinHTTP uses Windows Internet Options. Keep WinHTTP when environment proxy settings could disagree.
        if (new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" }.Any(key =>
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))) return false;
        var system = HttpClient.DefaultProxy;
        return system.IsBypassed(uri) || system.GetProxy(uri) is not { } endpoint || endpoint == uri;
    }

    internal static HttpMessageInvoker CreateDirect(bool compressed, string? pinnedHost = null, IPAddress? address = null) =>
        new(new SocketsHttpHandler
        {
            UseCookies = false, AllowAutoRedirect = false, MaxResponseDrainSize = 0,
            AutomaticDecompression = compressed ? DecompressionMethods.GZip | DecompressionMethods.Deflate : DecompressionMethods.None,
            UseProxy = ModAnonymousTransport.ProxySettings == LauncherProxySettings.SystemProxy,
            ConnectTimeout = TimeSpan.FromSeconds(pinnedHost == null ? 24 : 15),
            ConnectCallback = (context, token) =>
            {
                var uri = context.InitialRequestMessage.RequestUri!;
                var endpoint = context.DnsEndPoint;
                if (!IsUpdateHost(uri) || endpoint.Host != uri.IdnHost || endpoint.Port != 443 ||
                    (pinnedHost != null && pinnedHost != endpoint.Host))
                    throw new HttpRequestException(HttpRequestError.ConnectionError, "The update route changed.");
                if (address != null) // The sampler has already chosen this particular address.
                    return ConnectAsync(endpoint.Host, new IPEndPoint(address, 443), TimeSpan.FromSeconds(1.25), token);
                if (LauncherUpdateAddresses.BuiltInFor(endpoint.Host).IsEmpty)
                    return ConnectAsync(endpoint.Host, endpoint, TimeSpan.FromSeconds(4), token);
                return ConnectCandidatesAsync(endpoint.Host, LauncherUpdateAddresses.ResolveAsync, ConnectAsync, token);
            }
        });

    internal static async ValueTask<Stream> ConnectCandidatesAsync(string host,
        Func<string, CancellationToken, Task<IPAddress[]>> resolve,
        Func<string, EndPoint, TimeSpan, CancellationToken, ValueTask<Stream>> connect, CancellationToken token)
    {
        var addresses = await resolve(host, token).ConfigureAwait(false);
        for (int i = 0; i < addresses.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                return await connect(host, new IPEndPoint(addresses[i], 443), TimeSpan.FromSeconds(1.5), deadline.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (i + 1 < addresses.Length && !token.IsCancellationRequested &&
                ex is IOException or SocketException or AuthenticationException or OperationCanceledException)
            { /* No HTTP request is sent to an address that fails TCP or certificate validation. */ }
        }
        throw new SocketException((int)SocketError.HostNotFound);
    }

    internal static async ValueTask<Stream> ConnectAsync(string host, EndPoint endpoint, TimeSpan firstTimeout, CancellationToken token)
    {
        var socket = await OpenSocketAsync(endpoint, token).ConfigureAwait(false);
        var peer = (IPEndPoint)socket.RemoteEndPoint!;
        using var first = CancellationTokenSource.CreateLinkedTokenSource(token);
        first.CancelAfter(firstTimeout);
        try { return await AuthenticateAsync(socket, host, sendServerName: true, first.Token).ConfigureAwait(false); }
        catch (Exception ex) when (!token.IsCancellationRequested && (ex is IOException or SocketException ||
            ex is OperationCanceledException && first.IsCancellationRequested))
        {
            // No HTTP request has been sent. Certificate rejection throws AuthenticationException
            // and never selects this path. Retry the same peer, preserving the original HTTP host.
            AppDiagnostics.Log($"Launcher update: TLS handshake interrupted for {host}; retrying without SNI.");
        }
        token.ThrowIfCancellationRequested();
        var retry = await OpenSocketAsync(peer, token).ConfigureAwait(false);
        return await AuthenticateAsync(retry, host, sendServerName: false, token).ConfigureAwait(false);
    }

    private static async Task<Socket> OpenSocketAsync(EndPoint endpoint, CancellationToken token)
    {
        // A dual-mode DNS socket reports IPv4 peers as ::ffff:a.b.c.d. A new IPv6-only socket
        // cannot reconnect to that representation on Windows.
        if (endpoint is IPEndPoint { Address.IsIPv4MappedToIPv6: true } mapped)
            endpoint = new IPEndPoint(mapped.Address.MapToIPv4(), mapped.Port);
        var socket = endpoint.AddressFamily == AddressFamily.Unspecified
            ? new Socket(SocketType.Stream, ProtocolType.Tcp)
            : new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.NoDelay = true;
            await socket.ConnectAsync(endpoint, token).ConfigureAwait(false);
            return socket;
        }
        catch { socket.Dispose(); throw; }
    }

    private static async Task<SslStream> AuthenticateAsync(Socket socket, string host, bool sendServerName, CancellationToken token)
    {
        var tls = new SslStream(new NetworkStream(socket, ownsSocket: true));
        try
        {
            var options = new SslClientAuthenticationOptions
            {
                TargetHost = sendServerName ? host : string.Empty,
                ApplicationProtocols = [SslApplicationProtocol.Http11],
                AllowTlsResume = sendServerName
            };
            if (!sendServerName)
                options.RemoteCertificateValidationCallback = (_, cert, _, errors) => ValidForHost(host, cert, errors);
            await tls.AuthenticateAsClientAsync(options, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return tls;
        }
        catch { tls.Dispose(); throw; }
    }

    internal static bool ValidForHost(string host, X509Certificate? certificate, SslPolicyErrors errors) =>
        (errors & ~SslPolicyErrors.RemoteCertificateNameMismatch) == SslPolicyErrors.None &&
        certificate is X509Certificate2 leaf && leaf.MatchesHostname(host, allowWildcards: true, allowCommonName: false);

    protected override void Dispose(bool disposing)
    {
        if (disposing) direct.Dispose();
        base.Dispose(disposing);
    }
}
