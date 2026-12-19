using System.Net;
using System.Net.Http.Headers;
using SharpIpp;
using SharpIpp.Exceptions;
using SharpIpp.Models.Requests;
using SharpIpp.Models.Responses;
using SharpIpp.Protocol.Models;
using YRoute.Printing.Ipp;

namespace YRoute.Printing.Tests;

/// <summary>
/// Runs the client against SharpIppServer in-process: the request goes through the real IPP
/// encoding, is decoded on the "printer" side, and the test checks what arrived.
/// </summary>
public class IppPrintClientTests
{
    private static readonly Uri Printer = IppUri.Create("printer.test");

    [Fact]
    public async Task Print_sends_copies_duplex_tray_and_format()
    {
        var fake = new FakePrinter();
        using var client = new IppPrintClient(new HttpClient(fake));

        var result = await client.PrintPdfAsync(Printer, "%PDF-1.7 test"u8.ToArray(), new IppJobOptions
        {
            JobName = "Rechnung 42",
            Copies = 3,
            Sides = IppSides.TwoSidedLongEdge,
            MediaSource = "tray-2",
        });

        var req = Assert.IsType<PrintJobRequest>(fake.LastRequest);
        Assert.Equal("application/pdf", req.OperationAttributes!.DocumentFormat!.Value.Value.Value);
        Assert.Equal("Rechnung 42", req.OperationAttributes.JobName!.Value.Value);
        Assert.Equal(3, req.JobTemplateAttributes!.Copies!.Value.Value);
        Assert.Equal("two-sided-long-edge", req.JobTemplateAttributes.Sides!.Value.Value.Value);
        Assert.Equal("tray-2", req.JobTemplateAttributes.MediaCol!.Value.Value.MediaSource!.Value.Value.Value);
        Assert.Equal("%PDF-1.7 test", fake.LastDocument);
        Assert.Equal(17, result.JobId);
        Assert.False(result.AttributesSubstituted);
    }

    [Fact]
    public async Task Print_without_options_sends_no_job_template()
    {
        var fake = new FakePrinter();
        using var client = new IppPrintClient(new HttpClient(fake));

        await client.PrintJpegAsync(Printer, [0xFF, 0xD8, 0xFF]);

        var req = Assert.IsType<PrintJobRequest>(fake.LastRequest);
        Assert.Equal("image/jpeg", req.OperationAttributes!.DocumentFormat!.Value.Value.Value);
        Assert.Null(req.JobTemplateAttributes?.Copies);
        Assert.Null(req.JobTemplateAttributes?.Sides);
    }

    [Fact]
    public async Task Refused_pdf_raises_format_exception_with_supported_formats()
    {
        var fake = new FakePrinter { RefuseFormat = true };
        using var client = new IppPrintClient(new HttpClient(fake));

        var ex = await Assert.ThrowsAsync<IppDocumentFormatNotSupportedException>(
            () => client.PrintPdfAsync(Printer, [1, 2, 3]));

        Assert.Equal("application/pdf", ex.DocumentFormat);
        Assert.Contains("image/jpeg", ex.SupportedFormats);
        Assert.DoesNotContain("application/pdf", ex.SupportedFormats);
    }

    [Fact]
    public async Task Printer_info_maps_capabilities()
    {
        var fake = new FakePrinter();
        using var client = new IppPrintClient(new HttpClient(fake));

        var info = await client.GetPrinterInfoAsync(Printer);

        Assert.Equal("Brother MFC-Test", info.MakeAndModel);
        Assert.Equal("Office", info.Name);
        Assert.Equal("idle", info.State);
        Assert.True(info.SupportsPdf);
        Assert.Equal([IppSides.OneSided, IppSides.TwoSidedLongEdge], info.SidesSupported);
        Assert.Equal(["auto", "tray-1", "manual"], info.MediaSourcesSupported);
        Assert.Equal(99, info.MaxCopies);
    }

    [Fact]
    public void Zero_copies_is_rejected_before_sending()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => IppPrintClient.BuildPrintJobRequest(
            Printer, new MemoryStream(), "application/pdf", new IppJobOptions { Copies = 0 }, new IppClientOptions()));
    }

    [Theory]
    [InlineData(9100, 631)]
    [InlineData(515, 631)]
    [InlineData(0, 631)]
    [InlineData(8631, 8631)]
    public void Discovered_port_falls_back_to_631_when_not_ipp(int discovered, int expected)
        => Assert.Equal(expected, IppUri.CreateForDiscoveredPort("10.0.0.5", discovered).Port);

    [Fact]
    public void Uri_defaults()
    {
        Assert.Equal("ipp://10.0.0.5:631/ipp/print", IppUri.Create("10.0.0.5").ToString());
        Assert.Equal("ipps://p.local:443/ipp/print", IppUri.Create("p.local", 443, secure: true).ToString());
    }

    [Fact]
    public void Subnet_hosts_skip_network_and_broadcast()
    {
        var hosts = IppPrinterDiscovery.HostsOf(IPAddress.Parse("192.168.7.99"), 24).ToList();
        Assert.Equal(254, hosts.Count);
        Assert.Equal("192.168.7.1", hosts[0].ToString());
        Assert.Equal("192.168.7.254", hosts[^1].ToString());
    }

    private static IReadOnlyList<IReadOnlyDictionary<string, string>> Txt(params (string Key, string Value)[] kv)
        => [kv.ToDictionary(x => x.Key, x => x.Value)];

    [Fact]
    public void Announced_services_use_port_and_rp_and_prefer_plain_ipp()
    {
        var uris = IppPrinterDiscovery.AnnouncedUris("10.0.0.5",
        [
            ("Office._ipps._tcp.local.", 443, Txt(("rp", "ipp/print"))),
            ("Office._ipp._tcp.local.", 8631, Txt(("txtvers", "1"), ("rp", "printers/office"))),
        ]);
        Assert.Equal(["ipp://10.0.0.5:8631/printers/office", "ipps://10.0.0.5:443/ipp/print"], uris.Select(u => u.ToString()));
    }

    [Fact]
    public void Announced_service_without_rp_uses_default_path()
        => Assert.Equal("ipp://10.0.0.5:631/ipp/print",
            Assert.Single(IppPrinterDiscovery.AnnouncedUris("10.0.0.5", [("X._ipp._tcp.local.", 631, [])])).ToString());

    [Fact]
    public void IPv4_is_preferred()
        => Assert.Equal("10.0.0.5", IppPrinterDiscovery.PreferIPv4(["fe80::1", "10.0.0.5"]));

    [Fact]
    public void Merge_lists_a_host_once_but_keeps_its_queues()
    {
        static IppPrinterInfo P(string uri) => new() { Uri = new Uri(uri), Host = new Uri(uri).Host };
        var merged = IppPrinterDiscovery.MergeByHost(
            [P("ipp://10.0.0.5:631/printers/a"), P("ipp://10.0.0.5:631/printers/b")],
            [P("ipp://10.0.0.5:631/ipp/print"), P("ipp://10.0.0.6:631/ipp/print")]);
        Assert.Equal(["/printers/a", "/printers/b", "/ipp/print"], merged.Select(p => p.Uri.AbsolutePath));
    }

    [Fact]
    public async Task Probe_of_closed_port_returns_null_quickly()
    {
        using var client = new IppPrintClient();
        var discovery = new IppPrinterDiscovery(client, new IppDiscoveryOptions { ConnectTimeout = TimeSpan.FromMilliseconds(300) });
        // Port 1 on localhost is closed on any normal machine.
        Assert.Null(await discovery.ProbeAsync("127.0.0.1", port: 1));
    }

    /// <summary>An IPP "printer" behind an HttpMessageHandler, implemented with SharpIppServer.</summary>
    private sealed class FakePrinter : HttpMessageHandler
    {
        private readonly SharpIppServer _server = new();

        public bool RefuseFormat { get; init; }
        public object? LastRequest { get; private set; }
        public string? LastDocument { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStreamAsync(ct);
            var ippRequest = await _server.ReceiveRequestAsync(body, ct);
            LastRequest = ippRequest;

            object response;
            switch (ippRequest)
            {
                case PrintJobRequest pj:
                    using (var reader = new StreamReader(pj.Document!))
                        LastDocument = await reader.ReadToEndAsync(ct);
                    response = new PrintJobResponse
                    {
                        RequestId = pj.RequestId,
                        Version = pj.Version,
                        StatusCode = RefuseFormat ? IppStatusCode.ClientErrorDocumentFormatNotSupported : IppStatusCode.SuccessfulOk,
                        JobAttributes = new JobAttributes { JobId = 17, JobState = JobState.Pending },
                    };
                    break;
                case GetPrinterAttributesRequest gp:
                    response = new GetPrinterAttributesResponse
                    {
                        RequestId = gp.RequestId,
                        Version = gp.Version,
                        StatusCode = IppStatusCode.SuccessfulOk,
                        PrinterAttributes = new PrinterDescriptionAttributes
                        {
                            PrinterName = new StringWithLanguage("Office"),
                            PrinterMakeAndModel = new StringWithLanguage("Brother MFC-Test"),
                            PrinterState = new IppValue<PrinterState>(PrinterState.Idle),
                            DocumentFormatSupported = new IppValue<DocumentFormat[]>(RefuseFormat
                                ? [DocumentFormat.ImageJpeg, DocumentFormat.ImageUrf]
                                : [DocumentFormat.ApplicationPdf, DocumentFormat.ImageJpeg]),
                            SidesSupported = new IppValue<Sides[]>([Sides.OneSided, Sides.TwoSidedLongEdge]),
                            MediaSourceSupported = new IppValue<MediaSource[]>([MediaSource.Auto, MediaSource.Tray1, MediaSource.Manual]),
                            CopiesSupported = new IppValue<SharpIpp.Protocol.Models.Range>(new SharpIpp.Protocol.Models.Range(1, 99)),
                        },
                    };
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected request {ippRequest.GetType().Name}");
            }

            var output = new MemoryStream();
            await SendTypedAsync(response, output, ct);
            output.Position = 0;
            var content = new StreamContent(output);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/ipp");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }

        private Task SendTypedAsync(object response, Stream output, CancellationToken ct) => response switch
        {
            PrintJobResponse r => _server.SendResponseAsync(r, output, ct),
            GetPrinterAttributesResponse r => _server.SendResponseAsync(r, output, ct),
            _ => throw new InvalidOperationException(),
        };
    }
}
