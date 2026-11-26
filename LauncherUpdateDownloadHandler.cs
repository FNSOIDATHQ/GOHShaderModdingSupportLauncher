using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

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
    private HttpMessageInvoker? selectedRoute;
    private bool sampled;

    internal LauncherUpdateDownloadHandler(LauncherReleaseAsset asset)
        : this(asset, new LauncherUpdateTransport(compressed: false, static () => true), LauncherUpdateTransport.IsDirect,
            LauncherUpdateAddresses.ResolveAsync,
            (host, address) => LauncherUpdateTransport.CreateDirect(false, host, address)) { }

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
        var candidates = await resolve(uri.IdnHost, token).ConfigureAwait(false);
        if (candidates.Length < 2) return await base.SendAsync(request, token).ConfigureAwait(false);

        IPAddress? fastestAddress = null;
        double bestBytesPerSecond = 0;
        // Compare samples sequentially so candidates don't compete for the user's bandwidth.
        // Share at most 15 seconds of the transfer client's 30-second response-header deadline.
        var sampleLimit = TimeSpan.FromSeconds(Math.Min(3, 15d / candidates.Length));
        foreach (var address in candidates)
        {
            token.ThrowIfCancellationRequested();
            var route = openRoute(uri.IdnHost, address);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(sampleLimit);
            using var probe = new HttpRequestMessage(HttpMethod.Get, uri);
            foreach (var agent in request.Headers.UserAgent) probe.Headers.UserAgent.Add(agent);
            probe.Headers.AcceptEncoding.ParseAdd("identity");
            probe.Headers.Range = new RangeHeaderValue(0, SampleBytes - 1);
            try
            {
                var response = await route.SendAsync(probe, timeout.Token).ConfigureAwait(false);
                if (response.StatusCode is not (HttpStatusCode.PartialContent or HttpStatusCode.OK))
                {
                    if (response.Headers.RetryAfter == null && response.StatusCode is (HttpStatusCode.NotFound or
                        HttpStatusCode.Gone or HttpStatusCode.MisdirectedRequest or HttpStatusCode.RequestedRangeNotSatisfiable or
                        HttpStatusCode.RequestTimeout or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout))
                    {
                        response.Dispose();
                        continue;
                    }
                    // Pass host-wide limits, authentication errors and redirects back to the transfer client.
                    selectedRoute?.Dispose();
                    selectedRoute = route;
                    response.RequestMessage = request;
                    return response;
                }
                using (response)
                {
                    double speed = await MeasureSpeedAsync(response, timeout.Token, token).ConfigureAwait(false);
                    if (speed > bestBytesPerSecond)
                    {
                        selectedRoute?.Dispose();
                        selectedRoute = route;
                        fastestAddress = address;
                        bestBytesPerSecond = speed;
                    }
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested && (IsConnectionFailure(ex) ||
                ex is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } or IOException or OperationCanceledException))
            { /* Try the next address within the same download. */ }
            finally { if (route != selectedRoute) route.Dispose(); }
        }
        token.ThrowIfCancellationRequested();
        if (selectedRoute == null) return await base.SendAsync(request, token).ConfigureAwait(false);
        AppDiagnostics.Log($"Launcher update CDN: selected {fastestAddress} at {bestBytesPerSecond / 1048576:F2} MiB/s from {candidates.Length} candidates for {uri.IdnHost}.");
        return await selectedRoute.SendAsync(request, token).ConfigureAwait(false);
    }

    private async Task<double> MeasureSpeedAsync(HttpResponseMessage response,
        CancellationToken sampleToken, CancellationToken downloadToken)
    {
        var content = response.Content;
        var headers = content.Headers;
        bool partial = response.StatusCode == HttpStatusCode.PartialContent;
        if (partial && (headers.ContentRange is not { Unit: "bytes", From: 0, To: SampleBytes - 1 } range ||
            range.Length != asset.Size)) return 0;
        if (headers.ContentEncoding.Count != 0 || headers.ContentLength is long length && length != (partial ? SampleBytes : asset.Size) ||
            headers.ContentType?.MediaType is "text/html" or "application/xhtml+xml" or "application/json") return 0;
        using var input = await content.ReadAsStreamAsync(sampleToken).ConfigureAwait(false);
        var buffer = new byte[32 * 1024];
        // Start timing at the first payload byte. A short TLS handshake alone cannot win a download.
        if (await input.ReadAsync(buffer.AsMemory(0, 1), sampleToken).ConfigureAwait(false) == 0) return 0;
        long start = Stopwatch.GetTimestamp();
        int received = 1;
        try
        {
            while (received < SampleBytes)
            {
                var block = buffer.AsMemory(0, Math.Min(buffer.Length, SampleBytes - received));
                int count = await input.ReadAsync(block, sampleToken).ConfigureAwait(false);
                if (count == 0) return 0;
                received += count;
            }
        }
        catch (OperationCanceledException) when (sampleToken.IsCancellationRequested && !downloadToken.IsCancellationRequested)
        { /* Compare slow routes using the bytes delivered before the sample deadline. */ }
        return (received - 1) * (double)Stopwatch.Frequency / Math.Max(1, Stopwatch.GetTimestamp() - start);
    }

    internal static bool IsConnectionFailure(Exception ex) => ex is HttpRequestException
        { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or HttpRequestError.ResponseEnded };

    protected override void Dispose(bool disposing)
    {
        if (disposing) selectedRoute?.Dispose();
        base.Dispose(disposing);
    }
}
