# YRoute.Printing.Ipp

Send PDFs and images to network printers over **IPP / IPPS**, with **copies, duplex and input tray**, and find IPP printers on the local network. Pure .NET (net8.0, net10.0), works on Windows, Linux, macOS, Android and iOS. Built on [SharpIppNext](https://github.com/danielklecha/SharpIppNext).

```
dotnet add package YRoute.Printing.Ipp
```

## Print a PDF

```csharp
using YRoute.Printing.Ipp;

using var ipp = new IppPrintClient();
var printer = IppUri.Create("192.168.1.20");      // ipp://192.168.1.20:631/ipp/print

var job = await ipp.PrintPdfAsync(printer, File.ReadAllBytes("invoice.pdf"), new IppJobOptions
{
    JobName = "Invoice 2026-0042",
    Copies = 2,
    Sides = IppSides.TwoSidedLongEdge,   // duplex
    MediaSource = "tray-2",              // input tray (IPP keyword)
});
Console.WriteLine($"Job {job.JobId}, settings substituted: {job.AttributesSubstituted}");
```

By default the printer may substitute settings it cannot honour (for example duplex on a printer without a duplex unit) and reports this in `AttributesSubstituted`. Set `RequireExactAttributes = true` to make it refuse the job instead.

## Printers that cannot render PDF

Not every IPP printer renders PDF. Such a printer answers with `IppDocumentFormatNotSupportedException`, which lists what it does accept. Rasterise the pages yourself (for example with PDFtoImage or Docnet) and send one JPEG per page:

```csharp
var info = await ipp.GetPrinterInfoAsync(printer);
if (info.SupportsPdf)
    await ipp.PrintPdfAsync(printer, pdf, job);
else
    foreach (var page in RenderPagesAsJpeg(pdf, dpi: 300))
        await ipp.PrintJpegAsync(printer, page, job);
```

The library never re-sends a refused PDF as `application/octet-stream`: many printers accept that and print garbage.

## Printer capabilities

```csharp
IppPrinterInfo info = await ipp.GetPrinterInfoAsync(printer);
// info.MakeAndModel, info.State, info.StateReasons ("media-empty", "toner-low", …),
// info.DocumentFormatsSupported, info.SidesSupported, info.MediaSourcesSupported, info.MaxCopies
```

## Find printers

```csharp
var discovery = new IppPrinterDiscovery(ipp);
IReadOnlyList<IppPrinterInfo> printers = await discovery.FindAsync();   // mDNS and subnet scan together
IppPrinterInfo? one = await discovery.ProbeAsync("192.168.1.20");     // a single host
```

- `BrowseAsync` uses mDNS/Bonjour. It takes about 7 seconds, is independent of the subnet size, and uses the port and path the printer announces.
- `ScanAsync` probes every host of the local IPv4 subnets on port 631, so it also works where multicast is blocked. Networks larger than /22 are cut to the own /24; set `IppDiscoveryOptions.Networks` to scan other ranges.
- `FindAsync` runs both and lists each printer once.

On iOS add `NSLocalNetworkUsageDescription` and `NSBonjourServices` (`_ipp._tcp`, `_ipps._tcp`) to Info.plist; on Android mDNS needs the `CHANGE_WIFI_MULTICAST_STATE` permission and a held `MulticastLock`.

## IPPS and certificates

`ipps://` URIs use TLS. Office printers almost always present a self-signed certificate, so validation fails unless you opt in:

```csharp
using var ipp = new IppPrintClient(new IppClientOptions { AcceptUntrustedCertificates = true });
var printer = IppUri.Create("192.168.1.20", secure: true);
```

Only do this for printers on a network you trust. Authentication (HTTP Basic/Digest) is not supported yet; `RequestingUserName` is sent if set.

## Using your own HttpClient

```csharp
services.AddHttpClient("ipp");
var ipp = new IppPrintClient(factory.CreateClient("ipp"));
```

The client does not dispose an `HttpClient` you pass in.

## License

MIT
