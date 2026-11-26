using System.Net;
using System.Net.Sockets;

namespace GOHShaderModdingSupportLauncher;

internal static class LauncherUpdateAddresses
{
    // 2026-11-27 snapshot of ghapi.steam302.xyz and ghraw.steam302.xyz from the 302 config export:
    // https://github.com/BlockyDeer/CaddyConfig/blob/1cb1193b4e49e94b18b9611f02e8ba6c37c3f850/steamcommunity_302.caddy.json#L974-L1012
    // Independently checked with the original API hostname and a real release-assets byte range.
    private static readonly IPAddress[] api = Parse("20.27.177.116", "20.205.243.168", "140.82.112.6", "140.82.114.5", "140.82.121.6");
    private static readonly IPAddress[] assets = Parse("185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133");
    private static IPAddress[] Parse(params string[] values) => Array.ConvertAll(values, IPAddress.Parse);

    internal static ReadOnlySpan<IPAddress> BuiltInFor(string host) => host switch
    {
        "api.github.com" => api,
        "release-assets.githubusercontent.com" => assets,
        _ => []
    };

    internal static Task<IPAddress[]> ResolveAsync(string host, CancellationToken token) =>
        ResolveAsync(host, Dns.GetHostAddressesAsync, token);

    internal static async Task<IPAddress[]> ResolveAsync(string host,
        Func<string, CancellationToken, Task<IPAddress[]>> lookup, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        IPAddress[] answers;
        try { answers = await lookup(host, deadline.Token).ConfigureAwait(false); }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is SocketException or OperationCanceledException)
        { answers = []; }
        token.ThrowIfCancellationRequested();

        var dns = answers.Select(ip => ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).Where(IsPublicAddress).Distinct().ToArray();
        if (dns.Length > 1)
        {
            int otherFamily = Array.FindIndex(dns, ip => ip.AddressFamily != dns[0].AddressFamily);
            if (otherFamily > 1) (dns[1], dns[otherFamily]) = (dns[otherFamily], dns[1]);
        }
        var builtIn = BuiltInFor(host).ToArray();
        Random.Shared.Shuffle(builtIn);
        // Metadata connections try both sources early. Download sampling uses the entire deduplicated list.
        return dns.Take(1).Concat(builtIn.Take(1)).Concat(dns.Skip(1).Take(1))
            .Concat(builtIn.Skip(1)).Concat(dns.Skip(2)).Distinct().ToArray();
    }

    private static bool IsPublicAddress(IPAddress ip)
    {
        byte[] bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return (bytes[0] & 0xe0) == 0x20;
        return bytes[0] is > 0 and < 224 and not (10 or 127) &&
            !(bytes[0] == 169 && bytes[1] == 254 || bytes[0] == 192 && bytes[1] == 168 ||
              bytes[0] == 172 && bytes[1] is >= 16 and <= 31 || bytes[0] == 100 && bytes[1] is >= 64 and <= 127);
    }
}
