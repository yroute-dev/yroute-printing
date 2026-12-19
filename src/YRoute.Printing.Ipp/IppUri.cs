namespace YRoute.Printing.Ipp;

/// <summary>Builds printer URIs.</summary>
public static class IppUri
{
    /// <summary>The IPP port, 631.</summary>
    public const int DefaultPort = 631;

    /// <summary>The path most printers use for IPP Everywhere / AirPrint.</summary>
    public const string DefaultPath = "/ipp/print";

    /// <summary>
    /// Ports that never speak IPP. A network scan usually finds printers on 9100 (RAW) and
    /// stores that port; building <c>ipp://host:9100/…</c> from it fails. <see cref="CreateForDiscoveredPort"/>
    /// replaces these with 631.
    /// </summary>
    private static readonly int[] NonIppPorts = [9100, 515, 161, 21, 23, 80, 443];

    /// <summary>
    /// Builds <c>ipp://host:631/ipp/print</c> (or <c>ipps://</c> when <paramref name="secure"/> is set).
    /// </summary>
    public static Uri Create(string host, int port = 0, string path = DefaultPath, bool secure = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        return new UriBuilder(secure ? "ipps" : "ipp", host, port > 0 ? port : DefaultPort, path).Uri;
    }

    /// <summary>
    /// Like <see cref="Create"/>, but replaces a port known not to speak IPP (9100, 515, …) with 631.
    /// Use this when the port comes from a generic network scan.
    /// </summary>
    public static Uri CreateForDiscoveredPort(string host, int discoveredPort, string path = DefaultPath, bool secure = false)
        => Create(host, IsIppCandidatePort(discoveredPort) ? discoveredPort : DefaultPort, path, secure);

    internal static bool IsIppCandidatePort(int port) => port > 0 && !NonIppPorts.Contains(port);
}
