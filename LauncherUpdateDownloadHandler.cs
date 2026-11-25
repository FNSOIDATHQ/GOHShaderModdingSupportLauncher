using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

// One handler per download. Redirects and file validation belong to the existing transfer client.
internal sealed class LauncherUpdateDownloadHandler : DelegatingHandler
{
    internal const int SampleBytes = 256 * 1024;
    private const int MinimumAssetBytes = 8 * 1024 * 1024;
    private readonly LauncherReleaseAsset asset;
    private readonly Func<Uri, bool> isDirect;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> resolve;
    private readonly Func<string, IPAddress, HttpMessageInvoker> openRoute;
    private readonly List<HttpMessageInvoker> routes = [];
    private bool sampled;

    internal LauncherUpdateDownloadHandler(LauncherReleaseAsset asset)
        : this(asset, ModAnonymousTransport.Create(compressedContent: false), IsDirect,
            (host, token) => Dns.GetHostAddressesAsync(host, token), OpenRoute) { }

    internal LauncherUpdateDownloadHandler(LauncherReleaseAsset asset, HttpMessageHandler fallback,
        Func<Uri, bool> isDirect, Func<string, CancellationToken, Task<IPAddress[]>> resolve,
        Func<string, IPAddress, HttpMessageInvoker> openRoute) : base(fallback)
    {
        this.asset = asset;
        this.isDirect = isDirect;
        this.resolve = resolve;
        this.openRoute = openRoute;
        AssetApi = new($"https://api.github.com/repos/{GitHubLauncherUpdateClient.Repository}/releases/assets/{asset.Id}");
    }

    internal Uri AssetApi { get; }
    internal bool Allows(Uri uri) => uri == AssetApi || GitHubLauncherUpdateClient.IsDownloadHost(uri);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var uri = request.RequestUri!;
        if (uri == AssetApi)
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        if (sampled || asset.Size < MinimumAssetBytes || request.Headers.Range != null ||
            uri.IdnHost is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com") || !isDirect(uri))
            return await base.SendAsync(request, token).ConfigureAwait(false);

        sampled = true;
        IPAddress[] addresses;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            try { addresses = await resolve(uri.IdnHost, timeout.Token).ConfigureAwait(false); }
            catch (Exception ex) when (!token.IsCancellationRequested && ex is SocketException or OperationCanceledException)
            { addresses = []; }
        }
        var candidates = addresses.Where(IsPublicAddress).Distinct().ToList();
        if (candidates.Count < 2) return await base.SendAsync(request, token).ConfigureAwait(false);
        // Give both IP families a slot when DNS groups its answers by family.
        int otherFamily = candidates.FindIndex(ip => ip.AddressFamily != candidates[0].AddressFamily);
        if (otherFamily > 1) (candidates[1], candidates[otherFamily]) = (candidates[otherFamily], candidates[1]);

        HttpMessageInvoker? fastest = null;
        double bestSeconds = double.PositiveInfinity;
        foreach (var address in candidates.Take(3))
        {
            token.ThrowIfCancellationRequested();
            var route = openRoute(uri.IdnHost, address);
            routes.Add(route);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            using var probe = new HttpRequestMessage(HttpMethod.Get, uri);
            foreach (var agent in request.Headers.UserAgent) probe.Headers.UserAgent.Add(agent);
            probe.Headers.AcceptEncoding.ParseAdd("identity");
            probe.Headers.Range = new RangeHeaderValue(0, SampleBytes - 1);
            try
            {
                var timer = Stopwatch.StartNew();
                var response = await route.SendAsync(probe, timeout.Token).ConfigureAwait(false);
                // A server ignoring Range has already started the whole file. Use that stream.
                // Forward redirects and errors (including rate limits) to the normal transfer logic.
                if (response.StatusCode != HttpStatusCode.PartialContent)
                {
                    if (response.StatusCode != HttpStatusCode.RequestedRangeNotSatisfiable)
                    {
                        response.RequestMessage = request;
                        return response;
                    }
                    response.Dispose();
                    break;
                }
                using (response)
                {
                    double seconds = await EstimateTimeAsync(response.Content, timer, timeout.Token, token).ConfigureAwait(false);
                    if (seconds < bestSeconds) { fastest = route; bestSeconds = seconds; }
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested && (IsConnectionFailure(ex) || ex is IOException or OperationCanceledException))
            { /* Try the next address within the same download. */ }
        }
        token.ThrowIfCancellationRequested();
        return fastest != null
            ? await fastest.SendAsync(request, token).ConfigureAwait(false)
            : await base.SendAsync(request, token).ConfigureAwait(false);
    }

    private async Task<double> EstimateTimeAsync(HttpContent content, Stopwatch timer,
        CancellationToken sampleToken, CancellationToken downloadToken)
    {
        var headers = content.Headers;
        if (headers.ContentRange is not { Unit: "bytes", From: 0, To: SampleBytes - 1 } range ||
            range.Length != asset.Size || headers.ContentEncoding.Count != 0 ||
            headers.ContentLength is long length && length != SampleBytes) return double.PositiveInfinity;
        using var input = await content.ReadAsStreamAsync(sampleToken).ConfigureAwait(false);
        var buffer = new byte[32 * 1024];
        int first = await input.ReadAsync(buffer, sampleToken).ConfigureAwait(false);
        if (first == 0) return double.PositiveInfinity;
        double firstByte = timer.Elapsed.TotalSeconds;
        int received = first;
        try
        {
            while (received < SampleBytes)
            {
                var block = buffer.AsMemory(0, Math.Min(buffer.Length, SampleBytes - received));
                int count = await input.ReadAsync(block, sampleToken).ConfigureAwait(false);
                if (count == 0) return double.PositiveInfinity;
                received += count;
            }
        }
        catch (OperationCanceledException) when (sampleToken.IsCancellationRequested && !downloadToken.IsCancellationRequested)
        { /* Compare slow routes using the bytes delivered before the sample deadline. */ }
        return received == first ? double.PositiveInfinity
            : firstByte + asset.Size * (timer.Elapsed.TotalSeconds - firstByte) / (received - first);
    }

    internal static bool IsConnectionFailure(Exception ex) => ex is HttpRequestException
        { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or HttpRequestError.ResponseEnded };

    private static bool IsDirect(Uri uri)
    {
        var proxy = ModAnonymousTransport.ProxySettings;
        if (proxy == LauncherProxySettings.Direct) return true;
        if (proxy != LauncherProxySettings.SystemProxy) return false;
        // WinHTTP uses Windows Internet Options. HttpClient.DefaultProxy gives environment
        // variables precedence, so leave the request with WinHTTP when those could disagree.
        if (new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" }.Any(key =>
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))) return false;
        var system = HttpClient.DefaultProxy;
        return system.IsBypassed(uri) || system.GetProxy(uri) is not { } endpoint || endpoint == uri;
    }

    private static bool IsPublicAddress(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) return IsPublicAddress(ip.MapToIPv4());
        byte[] bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return (bytes[0] & 0xe0) == 0x20;
        return bytes[0] is > 0 and < 224 and not (10 or 127) &&
            !(bytes[0] == 169 && bytes[1] == 254 || bytes[0] == 192 && bytes[1] == 168 ||
              bytes[0] == 172 && bytes[1] is >= 16 and <= 31 || bytes[0] == 100 && bytes[1] is >= 64 and <= 127);
    }

    private static HttpMessageInvoker OpenRoute(string host, IPAddress address) => new(new SocketsHttpHandler
    {
        UseCookies = false, AllowAutoRedirect = false, MaxResponseDrainSize = 0,
        UseProxy = ModAnonymousTransport.ProxySettings == LauncherProxySettings.SystemProxy,
        ConnectCallback = async (context, token) =>
        {
            // Only the TCP destination changes. The request URI, SNI and certificate checks use the original hostname.
            if (context.DnsEndPoint.Host != host || context.DnsEndPoint.Port != 443)
                throw new HttpRequestException(HttpRequestError.ConnectionError, "The download route changed.");
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, 443), token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        }
    });

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var route in routes) route.Dispose();
        base.Dispose(disposing);
    }
}
