using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using GOHShaderModdingSupportLauncher.ModSubscriptions;

namespace GOHShaderModdingSupportLauncher;

// Delivered offline diagnostics. Synthetic downloads are read as bytes and never executed.
internal static class LauncherUpdateSmokeTest
{
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
    }

    private sealed class SampleStream(byte[] data, bool slow) : MemoryStream(data)
    {
        internal int BytesRead { get; private set; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (slow) await Task.Delay(8, token).ConfigureAwait(false);
            int count = await base.ReadAsync(buffer, token).ConfigureAwait(false);
            BytesRead += count;
            return count;
        }
    }

    private static void CheckDownloadRoutes()
    {
        var cdn = new Uri("https://release-assets.githubusercontent.com/fixture");
        var asset = new LauncherReleaseAsset("456", new Uri(GitHubLauncherUpdateClient.ReleasesPage, "/fixture"),
            16 * 1024 * 1024, new string('0', 64));
        var first = IPAddress.Parse("192.0.2.1");
        var dnsOnly = IPAddress.Parse("192.0.2.2");
        var builtIn = LauncherUpdateAddresses.BuiltInFor(cdn.Host).ToArray();
        var candidates = LauncherUpdateAddresses.ResolveAsync(cdn.Host, (_, _) =>
            Task.FromResult<IPAddress[]>([first, builtIn[0], first.MapToIPv6(), dnsOnly]), default).GetAwaiter().GetResult();
        Require(candidates.Length == builtIn.Length + 2 && candidates[^1].Equals(dnsOnly), "deduplicate both address sources");
        var quickest = candidates.Last(builtIn.Contains);
        Require(Array.IndexOf(candidates, quickest) >= 3, "fast built-in fixture is outside the first three candidates");
        const int sampleBytes = LauncherUpdateDownloadHandler.SampleBytes;
        byte[] sample = new byte[sampleBytes + 4096];
        var streams = new List<SampleStream>();
        var ordinary = new List<Uri>();
        var probes = new List<IPAddress>();
        IPAddress? winner = null;
        bool direct = true, ignoreRange = false;
        int lookups = 0;
        CancellationTokenSource? cancelDuringSample = null;
        LauncherUpdateDownloadHandler Create() => new(asset, new Handler((request, _) =>
        {
            ordinary.Add(request.RequestUri!);
            if (request.RequestUri!.Host == "api.github.com")
                Require(request.Headers.Accept.Single().MediaType == "application/octet-stream", "asset API media type");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }), _ => direct, (_, _) =>
        {
            lookups++;
            return Task.FromResult(candidates);
        }, (_, address) => new HttpMessageInvoker(new Handler((request, token) =>
        {
            Require(request.RequestUri == cdn, "original CDN hostname");
            if (request.Headers.Range == null)
            {
                winner = address;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("full file") });
            }
            var range = request.Headers.Range.Ranges.Single();
            Require(range.From == 0 && range.To == sampleBytes - 1, "bounded range");
            probes.Add(address);
            cancelDuringSample?.Cancel();
            token.ThrowIfCancellationRequested();
            if (!ignoreRange && address.Equals(first)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable));
            var stream = new SampleStream(sample, !address.Equals(quickest));
            streams.Add(stream);
            var result = new HttpResponseMessage(ignoreRange ? HttpStatusCode.OK : HttpStatusCode.PartialContent) { Content = new StreamContent(stream) };
            result.Content.Headers.ContentLength = ignoreRange ? asset.Size : sampleBytes;
            if (!ignoreRange) result.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, sampleBytes - 1, asset.Size);
            return Task.FromResult(result);
        })));

        using (var handler = Create())
        using (var client = new HttpClient(handler))
        {
            Require(handler.Allows(handler.AssetApi) && !handler.Allows(new Uri(handler.AssetApi, "457")), "only selected asset API URL");
            using var api = client.GetAsync(handler.AssetApi).GetAwaiter().GetResult();
            using var download = client.GetAsync(cdn).GetAwaiter().GetResult();
            Require(ordinary.SequenceEqual([handler.AssetApi]) && probes.SequenceEqual(candidates) && quickest.Equals(winner),
                "a fast built-in address wins despite working DNS and an earlier unusable candidate");
        }
        ignoreRange = true;
        quickest = dnsOnly;
        probes.Clear();
        streams.Clear();
        using (var client = new HttpClient(Create()))
        {
            Require(client.GetStringAsync(cdn).GetAwaiter().GetResult() == "full file" && probes.SequenceEqual(candidates) &&
                dnsOnly.Equals(winner) && streams.All(stream => stream.BytesRead == sampleBytes),
                "last DNS candidate wins; range-ignoring servers supply only the bounded sample");
        }
        direct = false;
        using (var client = new HttpClient(Create()))
        using (var download = client.GetAsync(cdn).GetAwaiter().GetResult())
            Require(ordinary.Last() == cdn && lookups == 2, "proxy route skips direct DNS and samples");
        direct = true;
        using (var client = new HttpClient(Create()))
        using (var request = new HttpRequestMessage(HttpMethod.Get, cdn))
        {
            request.Headers.Range = new RangeHeaderValue(500, null);
            using var download = client.SendAsync(request).GetAwaiter().GetResult();
            Require(lookups == 2, "resume skips initial samples");
        }
        using var cancel = new CancellationTokenSource();
        cancelDuringSample = cancel;
        probes.Clear();
        using (var client = new HttpClient(Create()))
        {
            try { client.GetAsync(cdn, cancel.Token).GetAwaiter().GetResult().Dispose(); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                Require(probes.SequenceEqual([first]), "cancellation stops candidate selection");
                return;
            }
            throw new InvalidOperationException("Route sampling ignored cancellation.");
        }
    }

    private static void Require(bool ok, string reason)
    { if (!ok) throw new InvalidOperationException("Launcher update: " + reason); }

    private static async Task CheckBackupAddressesAsync()
    {
        const string api = "api.github.com", cdn = "release-assets.githubusercontent.com";
        static Task<IPAddress[]> Missing(string _, CancellationToken token) =>
            Task.FromException<IPAddress[]>(new SocketException((int)SocketError.HostNotFound));
        var apiBackups = await LauncherUpdateAddresses.ResolveAsync(api, Missing, default).ConfigureAwait(false);
        var cdnBackups = await LauncherUpdateAddresses.ResolveAsync(cdn, Missing, default).ConfigureAwait(false);
        Require(apiBackups.Length > 1 && cdnBackups.Length > 1 && !apiBackups.Intersect(cdnBackups).Any(),
            "DNS failure leaves independent API and asset addresses");
        Require((await LauncherUpdateAddresses.ResolveAsync("github.com", Missing, default).ConfigureAwait(false)).Length == 0,
            "backup addresses are limited to their verified hostnames");

        var wrong = IPAddress.Parse("192.0.2.80");
        var mixed = await LauncherUpdateAddresses.ResolveAsync(cdn, (_, _) =>
            Task.FromResult<IPAddress[]>([wrong, IPAddress.Loopback, wrong.MapToIPv6(), IPAddress.Parse("192.0.2.81")]), default).ConfigureAwait(false);
        Require(mixed[0].Equals(wrong) && cdnBackups.All(mixed.Contains) &&
            !mixed.Contains(IPAddress.Loopback) && mixed.Distinct().Count() == mixed.Length, "all built-in addresses coexist with DNS answers");

        var attempted = new List<IPAddress>();
        ValueTask<Stream> Connect(string host, EndPoint peer, TimeSpan timeout, CancellationToken token)
        {
            var endpoint = (IPEndPoint)peer;
            Require(host == cdn && endpoint.Port == 443, "each candidate retains the original HTTPS hostname");
            attempted.Add(endpoint.Address);
            if (!cdnBackups.Contains(endpoint.Address)) throw new AuthenticationException("Fixture certificate mismatch.");
            return ValueTask.FromResult<Stream>(new MemoryStream());
        }
        using var connected = await LauncherUpdateTransport.ConnectCandidatesAsync(cdn, (_, _) => Task.FromResult(mixed),
            Connect, default).ConfigureAwait(false);
        Require(attempted.Count == 2 && attempted[0].Equals(wrong) && cdnBackups.Contains(attempted[1]),
            "reject incorrect DNS destination and connect through a verified candidate");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { await LauncherUpdateAddresses.ResolveAsync(api, (_, ct) => Task.FromCanceled<IPAddress[]>(ct), cancelled.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancelled.IsCancellationRequested) { return; }
        throw new InvalidOperationException("Address fallback ignored cancellation.");
    }

    private static async Task CheckTlsFallbackAsync()
    {
        const string host = "updates.example.test";
        using var key = RSA.Create(2048);
        var certRequest = new CertificateRequest("CN=fixture", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(host);
        certRequest.CertificateExtensions.Add(names.Build());
        using var generated = certRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // Schannel needs a named key container for the TLS server. The temporary key is removed on disposal.
        using var cert = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12), null);
        Require(LauncherUpdateTransport.ValidForHost(host, cert, SslPolicyErrors.RemoteCertificateNameMismatch) &&
            !LauncherUpdateTransport.ValidForHost("other.example.test", cert, SslPolicyErrors.None) &&
            !LauncherUpdateTransport.ValidForHost(host, cert, SslPolicyErrors.RemoteCertificateChainErrors) &&
            !LauncherUpdateTransport.ValidForHost(host, null, SslPolicyErrors.RemoteCertificateNotAvailable),
            "alternate handshake requires the original SAN and a trusted certificate chain");

        // No trust anchor is installed. Both the normal and fallback clients must reject the fixture certificate.
        foreach (bool interruptFirst in new[] { false, true })
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            string? receivedName = null;
            async Task Serve()
            {
                if (interruptFirst)
                {
                    using var interrupted = await listener.AcceptTcpClientAsync(deadline.Token).ConfigureAwait(false);
                    await interrupted.GetStream().ReadExactlyAsync(new byte[1], deadline.Token).ConfigureAwait(false);
                }
                using var connection = await listener.AcceptTcpClientAsync(deadline.Token).ConfigureAwait(false);
                using var tls = new SslStream(connection.GetStream());
                try
                {
                    await tls.AuthenticateAsServerAsync((_, hello, _, _) =>
                    {
                        receivedName = hello.ServerName ?? "";
                        return ValueTask.FromResult(new SslServerAuthenticationOptions { ServerCertificate = cert });
                    }, null, deadline.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or AuthenticationException) { }
            }
            var serving = Serve();
            try
            {
                // The fixture listens on IPv4 only. Exercise mapped-address handling without resolving localhost.
                var endpoint = (IPEndPoint)listener.LocalEndpoint;
                if (interruptFirst) endpoint = new IPEndPoint(endpoint.Address.MapToIPv6(), endpoint.Port);
                using var stream = await LauncherUpdateTransport.ConnectAsync(host, endpoint,
                    TimeSpan.FromSeconds(4), deadline.Token).ConfigureAwait(false);
                throw new InvalidOperationException("Untrusted TLS certificate was accepted.");
            }
            catch (AuthenticationException) { }
            await serving.ConfigureAwait(false);
            Require(receivedName == (interruptFirst ? "" : host) && !listener.Pending(),
                "interrupted handshake retries without SNI; certificate failure does not retry");
        }

        using var stalled = new TcpListener(IPAddress.Loopback, 0);
        stalled.Start();
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var connecting = LauncherUpdateTransport.ConnectAsync(host, stalled.LocalEndpoint, TimeSpan.FromSeconds(4), cancel.Token);
        using var peer = await stalled.AcceptTcpClientAsync(cancel.Token).ConfigureAwait(false);
        await peer.GetStream().ReadExactlyAsync(new byte[1], cancel.Token).ConfigureAwait(false);
        cancel.Cancel();
        try
        {
            using var stream = await connecting.ConfigureAwait(false);
            throw new InvalidOperationException("TLS connection ignored cancellation.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        Require(!stalled.Pending(), "cancellation does not initiate an alternate connection");
    }

    private static void Reject(Action action, string reason)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ModSourceException) { return; }
        throw new InvalidOperationException("Launcher update accepted " + reason);
    }

    internal static string Json(string tag, string digest, params string[] assetNames)
    {
        var assets = assetNames.Select((name, index) => $$"""
            {"id":{{456 + index}},"name":"{{name}}","state":"uploaded","size":512,"digest":"sha256:{{digest}}",
            "browser_download_url":"https://github.com/{{GitHubLauncherUpdateClient.Repository}}/releases/download/{{tag}}/{{name}}"}
            """);
        return $$"""
            {"id":123,"tag_name":"{{tag}}","draft":false,"prerelease":false,
            "html_url":"https://github.com/{{GitHubLauncherUpdateClient.Repository}}/releases/tag/{{tag}}",
            "body":"Release notes\nSecond line", "published_at":"2026-11-14T00:00:00Z","assets":[{{string.Join(",", assets)}}]}
            """;
    }

    private static HttpResponseMessage Response(HttpStatusCode code, string json = "", string? etag = null)
    {
        var response = new HttpResponseMessage(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (etag is not null) response.Headers.ETag = EntityTagHeaderValue.Parse(etag);
        return response;
    }

    private static GitHubLauncherUpdateClient Client(string path,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> get,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? download = null,
        ModHostLimiter? limiter = null, Func<DateTimeOffset>? clock = null)
    {
        limiter ??= new();
        return new(path,
            new AnonymousModHttpClient(new Handler(get), new ModHttpOptions { HostInterval = TimeSpan.Zero, MaxRetries = 0 }, limiter),
            new ModFileTransferClient(new Handler(download ?? ((_, _) => throw new InvalidOperationException("Unexpected download"))),
                new ModTransferOptions { AllowHost = GitHubLauncherUpdateClient.IsDownloadHost, HostInterval = TimeSpan.Zero, MaxRetries = 0 }, limiter), clock);
    }

    internal static void Run(string root)
    {
        string fixture = Directory.CreateDirectory(Path.Combine(root, "launcher-update")).FullName;
        int passed = 0;
        void Check(string name, Action action)
        {
            action(); passed++;
            AppDiagnostics.Log("Launcher update self-test: " + name);
            Console.WriteLine("PASS Launcher updater: " + name);
        }
        byte[] executable = new byte[512];
        using (var bytes = new MemoryStream(executable))
        using (var writer = new BinaryWriter(bytes))
        {
            writer.Write((ushort)0x5a4d); bytes.Position = 0x3c; writer.Write(64);
            bytes.Position = 64; writer.Write(0x4550u); writer.Write((ushort)0x8664);
            bytes.Position = 64 + 22; writer.Write((ushort)2); writer.Write((ushort)0x20b);
        }
        string digest = Convert.ToHexString(SHA256.HashData(executable));
        const string longName = "GOHShaderModdingSupportLauncher.exe", shortName = "GOHSMSLauncher.exe";
        string valid = Json("v4.01", digest, longName);
        var release = GitHubLauncherUpdateClient.ParseRelease(valid, "4.00");
        Check("throughput selection, proxy routing, HTTP Range and cancellation", CheckDownloadRoutes);
        Check("host-specific backup addresses after missing or incorrect DNS", () => CheckBackupAddressesAsync().GetAwaiter().GetResult());
        Check("TLS handshake recovery, certificate validation and cancellation", () => CheckTlsFallbackAsync().GetAwaiter().GetResult());
        string shortJson = Json("4.11", digest, shortName);
        var shortRelease = GitHubLauncherUpdateClient.ParseRelease(shortJson, "4.10");
        Check("numeric versions and v4.00 formatting", () =>
        {
            Require(GitHubLauncherUpdateClient.TryVersion("v4.00", out var a) && GitHubLauncherUpdateClient.TryVersion("4.0.0", out var b) && a == b, "version normalization");
            Require(GitHubLauncherUpdateClient.TryVersion("4.10", out a) && GitHubLauncherUpdateClient.TryVersion("4.9", out b) && a > b, "integer component ordering");
            foreach (string tag in new[] { "2.21Beta", "v4.01-beta", "4", "4.-1", "4.0+abc", "4.999999", "4.0.0.0.1" })
                Require(!GitHubLauncherUpdateClient.TryVersion(tag, out _), "invalid version " + tag);
        });
        Check("strictly newer release and exact asset", () => Require(release.State == LauncherUpdateState.Available && release.Asset?.Sha256 == digest, "valid release"));
        Check("4.11 short asset name and matching download URL", () =>
        {
            Require(shortRelease.State == LauncherUpdateState.Available && shortRelease.Asset?.DownloadUrl.AbsoluteUri ==
                $"https://github.com/{GitHubLauncherUpdateClient.Repository}/releases/download/4.11/{shortName}", "short asset URL");
            string mismatched = shortJson.Replace("/4.11/" + shortName, "/4.11/" + longName);
            Require(GitHubLauncherUpdateClient.ParseRelease(mismatched, "4.10").IssueKey == "LU_InvalidAsset", "mismatched asset URL");
        });
        Check("both supported names in one release are ambiguous", () =>
            Require(GitHubLauncherUpdateClient.ParseRelease(Json("4.11", digest, longName, shortName), "4.10").IssueKey == "LU_MissingAsset", "ambiguous assets"));
        Check("latest checks only offer strictly newer versions", () =>
        {
            Require(GitHubLauncherUpdateClient.ParseRelease(valid, "4.01.0") is { State: LauncherUpdateState.Current, Asset: null }, "same version");
            Require(GitHubLauncherUpdateClient.ParseRelease(valid, "4.02") is { State: LauncherUpdateState.LocalNewer, Asset: null }, "newer local");
        });
        Check("legacy Beta and preview flags", () =>
        {
            Require(GitHubLauncherUpdateClient.ParseRelease(Json("2.21Beta", digest, longName), "4.00").State == LauncherUpdateState.Unsupported, "old WPF Beta");
            Require(GitHubLauncherUpdateClient.ParseRelease(valid.Replace("\"prerelease\":false", "\"prerelease\":true"), "4.00").State == LauncherUpdateState.Unsupported, "prerelease");
            Require(GitHubLauncherUpdateClient.ParseRelease(valid.Replace("\"draft\":false", "\"draft\":true"), "4.00").State == LauncherUpdateState.Unsupported, "draft");
        });
        Check("missing asset and unknown current version", () =>
        {
            Require(GitHubLauncherUpdateClient.ParseRelease(Json("v4.01", digest, "GOHSMSLauncherWPF.exe"), "4.00").IssueKey == "LU_MissingAsset", "legacy asset");
            Require(GitHubLauncherUpdateClient.ParseRelease(valid, "Unknown").IssueKey == "LU_UnknownVersion", "unknown local");
        });
        Check("missing or invalid digest blocks installation", () =>
        {
            Require(GitHubLauncherUpdateClient.ParseRelease(valid.Replace("\"sha256:" + digest + "\"", "null"), "4.00").IssueKey == "LU_MissingDigest", "missing digest");
            Require(GitHubLauncherUpdateClient.ParseRelease(valid.Replace(digest, new string('z', 64)), "4.00").IssueKey == "LU_MissingDigest", "invalid digest");
        });
        Check("foreign repository and download URL are rejected", () =>
        {
            Reject(() => GitHubLauncherUpdateClient.ParseRelease(valid.Replace("https://github.com/", "https://example.com/"), "4.00"), "foreign release page");
            Require(GitHubLauncherUpdateClient.ParseRelease(valid.Replace("/releases/download/", "/other/download/"), "4.00").IssueKey == "LU_InvalidAsset", "foreign attachment");
            Reject(() => GitHubLauncherUpdateClient.ParseRelease("{}", "4.00"), "malformed metadata");
        });
        Check("conditional cache, restart reuse and forced refresh", () =>
        {
            string cache = Path.Combine(fixture, "cache.json");
            int requests = 0;
            var now = DateTimeOffset.UtcNow;
            using var client = Client(cache, (request, _) =>
            {
                Require(request.RequestUri == GitHubLauncherUpdateClient.LatestApi && request.Headers.Authorization is null, "fixed anonymous endpoint");
                Require(request.Headers.UserAgent.Count > 0 && request.Headers.Contains("X-GitHub-Api-Version"), "GitHub headers");
                requests++;
                if (requests == 1) return Task.FromResult(Response(HttpStatusCode.OK, valid, "\"release1\""));
                Require(request.Headers.IfNoneMatch.Single().Tag == "\"release1\"", "conditional ETag");
                return Task.FromResult(Response(HttpStatusCode.NotModified));
            }, clock: () => now);
            Require(!client.CheckAsync("4.00", false).GetAwaiter().GetResult().FromCache, "initial check");
            Require(client.CheckAsync("4.00", false).GetAwaiter().GetResult().FromCache && requests == 1, "six-hour cache");
            using (var reopened = Client(cache, (_, _) => throw new InvalidOperationException("Unexpected network"), clock: () => now))
                Require(reopened.CheckAsync("4.02", false).GetAwaiter().GetResult().Release.State == LauncherUpdateState.LocalNewer, "cached snapshot compares current version again");
            _ = client.CheckAsync("4.00", true).GetAwaiter().GetResult();
            Require(requests == 2, "manual refresh");
            now += TimeSpan.FromHours(7);
            _ = client.CheckAsync("4.00", false).GetAwaiter().GetResult();
            Require(requests == 3, "cache expiry");
        });
        Check("network and parse failures preserve the last snapshot", () =>
        {
            string cache = Path.Combine(fixture, "cache.json"), before = File.ReadAllText(cache);
            using (var client = Client(cache, (_, _) => Task.FromResult(Response(HttpStatusCode.OK, "{}"))))
                Reject(() => client.CheckAsync("4.00", true).GetAwaiter().GetResult(), "invalid network metadata");
            Require(File.ReadAllText(cache) == before, "parse failure cache preservation");
            using (var client = Client(cache, (_, _) => Task.FromResult(Response(HttpStatusCode.ServiceUnavailable))))
                Reject(() => client.CheckAsync("4.00", true).GetAwaiter().GetResult(), "network failure");
            Require(File.ReadAllText(cache) == before, "network failure cache preservation");
        });
        Check("shared anonymous GitHub quota cooldown", () =>
        {
            var limiter = new ModHostLimiter();
            using var client = Client(Path.Combine(fixture, "rate.json"), (_, _) =>
            {
                var response = Response(HttpStatusCode.Forbidden);
                response.Headers.Add("X-RateLimit-Remaining", "0");
                response.Headers.Add("X-RateLimit-Reset", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
                return Task.FromResult(response);
            }, limiter: limiter);
            try { _ = client.CheckAsync("4.00", true).GetAwaiter().GetResult(); throw new Exception("Expected rate limit"); }
            catch (ModSourceException ex) { Require(ex.Failure.Kind == ModSourceError.RateLimited && ex.Failure.RetryAfter > DateTimeOffset.UtcNow, "quota retry time"); }
            Require(limiter.GitHubCooldowns.ContainsKey("core"), "shared core quota");
        });
        Check("404 and damaged cache recover independently", () =>
        {
            string path = Path.Combine(fixture, "missing.json");
            File.WriteAllText(path, "damaged");
            using var client = Client(path, (_, _) => Task.FromResult(Response(HttpStatusCode.NotFound)));
            Require(client.CheckAsync("4.00", false).GetAwaiter().GetResult().Release.State == LauncherUpdateState.NoRelease, "no public release");
        });

        string install = Directory.CreateDirectory(Path.Combine(fixture, "安装 O'Brien [test] $data")).FullName;
        string target = Path.Combine(install, "installed launcher.exe"), backup = Path.Combine(install, "old.exe");
        File.WriteAllText(target, "old version");
        LauncherUpdate.Candidate Download(byte[] bytes, LauncherRelease selected, Action<long, long?>? report = null, CancellationToken token = default)
        {
            using var client = Client(Path.Combine(fixture, "download.json"), (_, _) => throw new Exception("Unexpected metadata request"), (request, _) =>
            {
                Require(request.Headers.Authorization is null, "anonymous binary request");
                Require(request.RequestUri == selected.Asset?.DownloadUrl, "request uses the selected asset URL");
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
                response.Content.Headers.ContentType = new("application/octet-stream");
                return Task.FromResult(response);
            });
            return client.DownloadAsync(selected, target, report ?? ((_, _) => { }), token).GetAwaiter().GetResult();
        }
        Check("paged history and verified download of an older target", () =>
        {
            string cache = Path.Combine(fixture, "history.json");
            var first = Enumerable.Range(1, GitHubLauncherUpdateClient.HistoryPageSize)
                .Select(i => Json("5." + i, digest, shortName)).ToArray();
            string preview = Json("4.00-beta", digest, shortName).Replace("\"prerelease\":false", "\"prerelease\":true");
            string draft = Json("6.0", digest, shortName).Replace("\"draft\":false", "\"draft\":true");
            string firstPage = "[" + string.Join(",", first) + "]";
            string lastPage = "[" + string.Join(",", first[^1], valid, preview, draft, Json("1.2", digest, "legacy.exe")) + "]";
            int page = 0;
            using var client = Client(cache, (request, _) =>
            {
                page++;
                Require(request.RequestUri == new Uri($"https://api.github.com/repos/{GitHubLauncherUpdateClient.Repository}/releases?per_page={first.Length}&page={page}")
                    && request.Headers.Authorization is null, "paged anonymous release list");
                return Task.FromResult(Response(HttpStatusCode.OK, page switch { 1 => firstPage, 2 => lastPage, _ => throw new Exception("Unexpected page") }));
            });
            var history = client.GetHistoryAsync("5.1", default).GetAwaiter().GetResult();
            Require(page == 2 && history.Count == first.Length + 3 && !File.Exists(cache), "all public tags once, independent of latest cache");
            Require(history[0] is { State: LauncherUpdateState.Current, Asset: not null }, "current version is reinstallable");
            Require(history[^2] is { IsPrerelease: true, State: LauncherUpdateState.ManualOnly, Asset: not null }, "explicit pre-release selection");
            Require(history[^1] is { IssueKey: "LU_MissingAsset", Asset: null } && history[^1].PageUrl.AbsolutePath.EndsWith("/tag/1.2"), "incompatible release remains browsable");
            var older = history[^3];
            Require(older is { State: LauncherUpdateState.LocalNewer, Tag: "v4.01" }, "older release on the second page");
            var candidate = Download(executable, older);
            try { Require(LauncherUpdate.Hash(candidate.Source) == digest && File.ReadAllText(target) == "old version", "verified selected downgrade"); }
            finally { client.CleanDownload(candidate); }
        });
        Check("verified streaming download preserves the installed file", () =>
        {
            long progress = 0;
            var candidate = Download(executable, shortRelease, (done, _) => progress = done);
            Require(progress == 512 && File.ReadAllText(target) == "old version" && LauncherUpdate.Hash(candidate.Source) == digest, "verified download");
            using var cleanup = Client(Path.Combine(fixture, "download.json"), (_, _) => throw new Exception());
            cleanup.CleanDownload(candidate);
        });
        Check("checksum mismatch leaves target and download storage intact", () =>
        {
            var changed = executable.ToArray(); changed[^1] = 1;
            Reject(() => Download(changed, release), "checksum mismatch");
            Require(File.ReadAllText(target) == "old version", "checksum target preservation");
            Require(!Directory.EnumerateDirectories(Path.Combine(fixture, "Updates")).Any(), "failed download cleanup");
        });
        Check("declared size and executable type", () =>
        {
            Reject(() => Download(executable[..128], release), "truncated file");
            var wrong = executable.ToArray(); wrong[68] = 0x4c; wrong[69] = 0x01;
            var selected = GitHubLauncherUpdateClient.ParseRelease(Json("v4.01", Convert.ToHexString(SHA256.HashData(wrong)), longName), "4.00");
            Reject(() => Download(wrong, selected), "x86 executable");
        });
        Check("cancelled downloads keep the installed program", () =>
        {
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            try { _ = Download(executable, release, token: cancel.Token); throw new Exception("Expected cancellation"); }
            catch (OperationCanceledException) { }
            Require(File.ReadAllText(target) == "old version", "cancel target preservation");
        });
        Check("download redirects stay on official hosts", () =>
        {
            using var client = Client(Path.Combine(fixture, "redirect.json"), (_, _) => throw new Exception(), (_, _) =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.Redirect);
                response.Headers.Location = new Uri("https://example.com/update.exe");
                return Task.FromResult(response);
            });
            Reject(() => client.DownloadAsync(release, target, (_, _) => { }, default).GetAwaiter().GetResult(), "foreign redirect");
        });

        string source = Path.Combine(fixture, "verified.exe");
        File.WriteAllBytes(source, executable);
        LauncherUpdate.Candidate Candidate() => new(source, target, LauncherUpdate.Hash(source), LauncherUpdate.Hash(target));
        int Apply(LauncherUpdate.Prepared update, bool restartFailure = false)
        {
            string script = LauncherUpdate.BuildScript(update, int.MaxValue, restart: false);
            if (restartFailure) script = script.Replace("# Restart disabled for regression tests.", "throw 'Simulated restart failure.'");
            var info = LauncherUpdate.CreateHelperStartInfo(script);
            info.RedirectStandardError = true;
            info.Environment["PSModulePath"] = Path.Combine(fixture, "empty-modules");
            using var helper = Process.Start(info)!;
            if (!helper.WaitForExit(45000)) { helper.Kill(); throw new TimeoutException("Update helper timed out."); }
            if (helper.ExitCode != 0)
            {
                string failure = helper.StandardError.ReadToEnd();
                AppDiagnostics.Log("Update helper diagnostic: " + failure);
                Console.WriteLine("Update helper diagnostic: " + failure.Replace("#< CLIXML", ""));
            }
            return helper.ExitCode;
        }
        Check("atomic replacement and old.exe preservation", () =>
        {
            var prepared = LauncherUpdate.Prepare(Candidate());
            Require(File.ReadAllText(target) == "old version" && !File.Exists(backup), "preparation does not replace target");
            Require(Apply(prepared) == 0 && LauncherUpdate.Hash(target) == digest && File.ReadAllText(backup) == "old version", "atomic replacement");
            Reject(() => LauncherUpdate.Prepare(Candidate()), "existing backup");
            File.Delete(backup); File.WriteAllText(target, "old version");
        });
        Check("failed restart restores the previous executable", () =>
        {
            Require(Apply(LauncherUpdate.Prepare(Candidate()), restartFailure: true) == 1, "restart failure status");
            Require(File.ReadAllText(target) == "old version" && !File.Exists(backup), "automatic recovery");
            Require(File.Exists(target + ".update-error.log"), "recovery log");
        });
        Check("changed staged bytes cannot be applied", () =>
        {
            var prepared = LauncherUpdate.Prepare(Candidate());
            File.WriteAllText(prepared.Staged, "tampered");
            Require(Apply(prepared) == 1 && File.ReadAllText(target) == "old version" && !File.Exists(backup), "staged hash check");
        });
        Check("changed installed bytes cannot be overwritten", () =>
        {
            var prepared = LauncherUpdate.Prepare(Candidate());
            File.WriteAllText(target, "another update");
            Require(Apply(prepared) == 1 && File.ReadAllText(target) == "another update" && !File.Exists(backup), "target hash check");
            File.WriteAllText(target, "old version");
        });
        Check("late backup conflicts preserve every file", () =>
        {
            var prepared = LauncherUpdate.Prepare(Candidate());
            File.WriteAllText(backup, "existing backup");
            Require(Apply(prepared) == 1 && File.ReadAllText(target) == "old version" && File.ReadAllText(backup) == "existing backup", "late backup conflict");
            File.Delete(backup);
        });
        Check("preparation rejects changed source and shared dotnet host", () =>
        {
            var candidate = Candidate(); File.WriteAllText(source, "changed source");
            Reject(() => LauncherUpdate.Prepare(candidate), "changed source");
            Require(!Directory.EnumerateFiles(install, "*.tmp").Any(), "failed preparation cleanup");
            string host = Path.Combine(install, "dotnet.exe"); File.WriteAllText(host, "shared host");
            Reject(() => LauncherUpdate.CheckTarget(host), "dotnet host");
        });
        AppDiagnostics.Log($"Launcher update self-test passed: {passed} checks.");
    }
}
