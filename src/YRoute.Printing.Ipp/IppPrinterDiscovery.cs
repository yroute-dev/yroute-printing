using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Zeroconf;

namespace YRoute.Printing.Ipp;

/// <summary>Settings for <see cref="IppPrinterDiscovery"/>.</summary>
public sealed class IppDiscoveryOptions
{
    /// <summary>How long to wait for port 631 to accept a connection. Default 700 ms.</summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromMilliseconds(700);

    /// <summary>How long to wait for the IPP answer once the port is open. Default 5 seconds.</summary>
    public TimeSpan ProbeTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How long to collect mDNS answers per service type in <see cref="IppPrinterDiscovery.BrowseAsync"/>. Default 3 seconds, so a search takes about 7 seconds with IPPS and half that without.</summary>
    public TimeSpan BrowseTime { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Hosts probed at the same time during a subnet scan. Default 64.</summary>
    public int MaxConcurrency { get; set; } = 64;

    /// <summary>Also try <c>ipps://</c> when plain IPP does not answer. Needs a client that accepts the printer's certificate.</summary>
    public bool TryIpps { get; set; } = true;

    /// <summary>
    /// Networks to scan, as <c>(network address, prefix length)</c>. Empty (default) means every
    /// IPv4 network of the active network adapters; networks larger than /22 are cut to the
    /// machine's own /24 so a scan stays under a few seconds.
    /// </summary>
    public IList<(IPAddress Network, int PrefixLength)> Networks { get; } = [];
}

/// <summary>
/// Finds IPP printers.
/// <para/>
/// <see cref="BrowseAsync"/> asks the network with mDNS/Bonjour and is independent of the
/// subnet size. <see cref="ScanAsync"/> probes every address on port 631: needs no multicast, but
/// covers only small subnets. <see cref="FindAsync"/> runs both and merges the results.
/// </summary>
public sealed class IppPrinterDiscovery
{
    private static readonly string[] Paths = ["/ipp/print", "/ipp/printer", "/ipp", "/"];

    private readonly IppPrintClient _client;
    private readonly IppDiscoveryOptions _options;

    /// <summary>Creates a discovery that queries printers through <paramref name="client"/>.</summary>
    public IppPrinterDiscovery(IppPrintClient client, IppDiscoveryOptions? options = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _options = options ?? new IppDiscoveryOptions();
    }

    /// <summary>
    /// Checks one host. Returns the printer, or <c>null</c> if nothing on port 631 answers IPP.
    /// </summary>
    public async Task<IppPrinterInfo?> ProbeAsync(string host, int port = IppUri.DefaultPort, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (!await IsPortOpenAsync(host, port, _options.ConnectTimeout, cancellationToken).ConfigureAwait(false))
            return null;

        var secureOptions = _options.TryIpps ? new[] { false, true } : [false];
        foreach (var secure in secureOptions)
        {
            foreach (var path in Paths)
            {
                if (await TryGetInfoAsync(IppUri.Create(host, port, path, secure), cancellationToken).ConfigureAwait(false) is { } info)
                    return info;
            }
        }
        return null;
    }

    /// <summary>Runs <see cref="BrowseAsync"/> and <see cref="ScanAsync"/> together; each printer is listed once.</summary>
    public async Task<IReadOnlyList<IppPrinterInfo>> FindAsync(CancellationToken cancellationToken = default)
    {
        var browse = BrowseAsync(cancellationToken);
        var scan = ScanAsync(cancellationToken);
        await Task.WhenAll(browse, scan).ConfigureAwait(false);
        return MergeByHost(await browse.ConfigureAwait(false), await scan.ConfigureAwait(false));
    }

    /// <summary>
    /// Finds printers that announce themselves with mDNS/Bonjour (<c>_ipp._tcp</c>, <c>_ipps._tcp</c>),
    /// using the port and path they announce. Returns only printers that also answer IPP.
    /// On iOS and Android the app needs the platform's local network / multicast permission.
    /// </summary>
    public async Task<IReadOnlyList<IppPrinterInfo>> BrowseAsync(CancellationToken cancellationToken = default)
    {
        // One query per service type: asking for both at once makes Zeroconf 3.7 lose answers.
        string[] protocols = _options.TryIpps ? [IppService, IppsService] : [IppService];
        var answers = await Task.WhenAll(protocols.Select(p =>
            ZeroconfResolver.ResolveAsync(p, _options.BrowseTime, cancellationToken: cancellationToken))).ConfigureAwait(false);

        var hosts = answers.SelectMany(a => a)
            .Select(h => (Address: PreferIPv4(h.IPAddresses), Services: h.Services.Values))
            .Where(h => h.Address is not null)
            .GroupBy(h => h.Address!, h => h.Services);

        var found = await Task.WhenAll(hosts.Select(async host =>
        {
            var printers = new List<IppPrinterInfo>();
            var uris = AnnouncedUris(host.Key, host.SelectMany(s => s).Select(s => (s.Name, s.Port, s.Properties)));
            // IPPS usually repeats the queues already reachable over plain IPP.
            foreach (var group in uris.GroupBy(u => u.Scheme))
            {
                foreach (var uri in group)
                    if (await TryGetInfoAsync(uri, cancellationToken).ConfigureAwait(false) is { } info)
                        printers.Add(info);
                if (printers.Count > 0)
                    return printers;
            }
            // Some printers announce a path they do not serve: try the usual ones.
            if (await ProbeAsync(host.Key, uris.Count > 0 ? uris[0].Port : IppUri.DefaultPort, cancellationToken).ConfigureAwait(false) is { } probed)
                printers.Add(probed);
            return printers;
        })).ConfigureAwait(false);
        return Merge(found.SelectMany(p => p));
    }

    /// <summary>
    /// Scans the local IPv4 subnets (or <see cref="IppDiscoveryOptions.Networks"/>) and returns
    /// every printer that answers IPP.
    /// </summary>
    public async Task<IReadOnlyList<IppPrinterInfo>> ScanAsync(CancellationToken cancellationToken = default)
    {
        var hosts = (_options.Networks.Count > 0 ? _options.Networks : LocalNetworks())
            .SelectMany(n => HostsOf(n.Network, n.PrefixLength))
            .Distinct()
            .ToList();

        var found = new List<IppPrinterInfo>();
        using var gate = new SemaphoreSlim(Math.Max(1, _options.MaxConcurrency));
        var tasks = hosts.Select(async host =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var printer = await ProbeAsync(host.ToString(), IppUri.DefaultPort, cancellationToken).ConfigureAwait(false);
                if (printer is not null)
                    lock (found) found.Add(printer);
            }
            finally { gate.Release(); }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);

        return found.OrderBy(p => p.Host, StringComparer.Ordinal).ToList();
    }

    private const string IppService = "_ipp._tcp.local.";
    private const string IppsService = "_ipps._tcp.local.";

    private async Task<IppPrinterInfo?> TryGetInfoAsync(Uri uri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.ProbeTimeout);
        try
        {
            return await _client.GetPrinterInfoAsync(uri, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or IppPrintException or InvalidOperationException) { return null; }
    }

    /// <summary>URIs from announced services, plain IPP first. The path is the TXT key <c>rp</c>.</summary>
    internal static IReadOnlyList<Uri> AnnouncedUris(string address, IEnumerable<(string Name, int Port, IReadOnlyList<IReadOnlyDictionary<string, string>> Txt)> services)
        => services
            .Select(s =>
            {
                var rp = s.Txt.SelectMany(t => t).FirstOrDefault(kv => kv.Key.Equals("rp", StringComparison.OrdinalIgnoreCase)).Value;
                var path = string.IsNullOrWhiteSpace(rp) ? IppUri.DefaultPath : "/" + rp.Trim().TrimStart('/');
                return (Secure: s.Name.Contains("_ipps.", StringComparison.OrdinalIgnoreCase), s.Port, Path: path);
            })
            .OrderBy(s => s.Secure)
            .Select(s => IppUri.Create(address, s.Port, s.Path, s.Secure))
            .Distinct()
            .ToList();

    internal static string? PreferIPv4(IEnumerable<string> addresses)
    {
        var all = addresses.ToList();
        return all.FirstOrDefault(a => IPAddress.TryParse(a, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork) ?? all.FirstOrDefault();
    }

    /// <summary>Announced printers, plus scanned ones on hosts that announced nothing.</summary>
    internal static IReadOnlyList<IppPrinterInfo> MergeByHost(IReadOnlyList<IppPrinterInfo> announced, IReadOnlyList<IppPrinterInfo> scanned)
    {
        var known = announced.Select(p => p.Host).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Merge(announced.Concat(scanned.Where(p => !known.Contains(p.Host))));
    }

    /// <summary>One entry per URI; the first one wins. A host may serve several queues (CUPS).</summary>
    internal static IReadOnlyList<IppPrinterInfo> Merge(IEnumerable<IppPrinterInfo> printers)
        => printers.DistinctBy(p => p.Uri).OrderBy(p => p.Host, StringComparer.Ordinal).ToList();

    internal static async Task<bool> IsPortOpenAsync(string host, int port, TimeSpan timeout, CancellationToken ct)
    {
        using var tcp = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await tcp.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
        catch (SocketException) { return false; }
    }

    internal static IEnumerable<(IPAddress Network, int PrefixLength)> LocalNetworks()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            foreach (var addr in nic.GetIPProperties().UnicastAddresses)
            {
                if (addr.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(addr.Address))
                    continue;
                var prefix = addr.PrefixLength is > 0 and <= 32 ? addr.PrefixLength : 24;
                if (prefix < 22) prefix = 24;   // keep a scan of a large network to the own /24
                yield return (NetworkOf(addr.Address, prefix), prefix);
            }
        }
    }

    internal static IEnumerable<IPAddress> HostsOf(IPAddress network, int prefixLength)
    {
        if (prefixLength is < 16 or > 30)
            throw new ArgumentOutOfRangeException(nameof(prefixLength), prefixLength, "Only /16 to /30 networks can be scanned.");
        var start = ToUInt(NetworkOf(network, prefixLength));
        var count = 1u << (32 - prefixLength);
        for (var i = 1u; i < count - 1; i++)   // skip network and broadcast address
            yield return FromUInt(start + i);
    }

    private static IPAddress NetworkOf(IPAddress address, int prefixLength)
    {
        var mask = prefixLength == 0 ? 0u : uint.MaxValue << (32 - prefixLength);
        return FromUInt(ToUInt(address) & mask);
    }

    private static uint ToUInt(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    private static IPAddress FromUInt(uint v)
        => new([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
}
