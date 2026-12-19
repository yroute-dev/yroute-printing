using System.Runtime.Versioning;
using System.Text;

namespace YRoute.Printing.Zpl;

/// <summary>
/// Prints ZPL on a label printer through an <see cref="IZplTransport"/>.
/// </summary>
/// <example>
/// <code>
/// var printer = ZplPrinter.ForNetwork("192.168.1.50");               // Godex/Zebra on LAN, port 9100
/// var size = new ZplLabelSize(50, 25, GodexDpi.G530);                 // 50 × 25 mm at 300 dpi
/// await printer.PrintAsync(new ProductLabel { Name = "Pellets 15 kg", PriceText = "6,90 €", Ean13 = "4006381333931" }, size);
/// </code>
/// </example>
public sealed class ZplPrinter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Creates a printer that sends through <paramref name="transport"/>.</summary>
    public ZplPrinter(IZplTransport transport)
        => Transport = transport ?? throw new ArgumentNullException(nameof(transport));

    /// <summary>The transport in use.</summary>
    public IZplTransport Transport { get; }

    /// <summary>A printer on the network, RAW port 9100.</summary>
    public static ZplPrinter ForNetwork(string host, int port = 9100, TimeSpan? timeout = null)
        => new(new TcpZplTransport(host, port, timeout));

    /// <summary>A printer behind a Windows print queue (typically USB).</summary>
    [SupportedOSPlatform("windows")]
    public static ZplPrinter ForWindowsQueue(string queueName)
        => new(new WindowsRawQueueTransport(queueName));

    /// <summary>Sends ready-made ZPL, encoded as UTF-8.</summary>
    public Task PrintAsync(string zpl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(zpl);
        return Transport.SendAsync(Utf8NoBom.GetBytes(zpl), cancellationToken);
    }

    /// <summary>Prints a <see cref="ProductLabel"/> in <paramref name="size"/>.</summary>
    public Task PrintAsync(ProductLabel label, ZplLabelSize size, int copies = 1, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(label);
        return PrintAsync(label.ToZpl(size, copies), cancellationToken);
    }
}
