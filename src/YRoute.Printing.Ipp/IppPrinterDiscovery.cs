using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace YRoute.Printing.Ipp;

/// <summary>Settings for <see cref="IppPrinterDiscovery"/>.</summary>
public sealed class IppDiscoveryOptions
{
    /// <summary>How long to wait for port 631 to accept a connection. Default 700 ms.</summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromMilliseconds(700);

    /// <summary>How long to wait for the IPP answer once the port is open. Default 5 seconds.</summary>
    public TimeSpan ProbeTimeout { get; set; } = TimeSpan.FromSeconds(5);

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
/// Finds IPP printers by probing hosts on port 631 with Get-Printer-Attributes.
/// <para/>
/// This works on every platform and needs no multicast, so it also finds printers in networks
/// where mDNS/Bonjour is filtered. It only sees the local IPv4 subnets.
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
                cancellationToken.ThrowIfCancellationRequested();
                var uri = IppUri.Create(host, port, path, secure);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(_options.ProbeTimeout);
                try
                {
                    return await _client.GetPrinterInfoAsync(uri, timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { /* timeout: next candidate */ }
                catch (Exception ex) when (ex is HttpRequestException or IOException or IppPrintException or InvalidOperationException) { /* next candidate */ }
            }
        }
        return null;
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
