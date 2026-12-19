using SharpIpp;
using SharpIpp.Exceptions;
using SharpIpp.Models.Requests;
using SharpIpp.Models.Responses;
using SharpIpp.Protocol.Models;

namespace YRoute.Printing.Ipp;

/// <summary>
/// Sends documents to an IPP printer and reads its capabilities.
/// <para/>
/// Create one instance and reuse it; it is safe for concurrent use. Dispose it when done
/// unless you passed in your own <see cref="HttpClient"/>.
/// </summary>
/// <example>
/// <code>
/// using var ipp = new IppPrintClient();
/// var printer = IppUri.Create("192.168.1.20");            // ipp://192.168.1.20:631/ipp/print
/// await ipp.PrintPdfAsync(printer, File.ReadAllBytes("invoice.pdf"),
///     new IppJobOptions { JobName = "Invoice 42", Copies = 2, Sides = IppSides.TwoSidedLongEdge, MediaSource = "tray-1" });
/// </code>
/// </example>
public sealed class IppPrintClient : IDisposable
{
    private readonly SharpIppClient _client;
    private readonly HttpClient? _ownedHttp;
    private readonly IppClientOptions _options;

    /// <summary>Creates a client with its own HTTP connection handling.</summary>
    public IppPrintClient(IppClientOptions? options = null)
    {
        _options = options ?? new IppClientOptions();
        var handler = new HttpClientHandler();
        if (_options.AcceptUntrustedCertificates)
            handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        _ownedHttp = new HttpClient(handler) { Timeout = _options.Timeout };
        _client = new SharpIppClient(_ownedHttp);
    }

    /// <summary>
    /// Creates a client on top of an existing <see cref="HttpClient"/> (for example from
    /// <c>IHttpClientFactory</c>). TLS and timeout settings are then the caller's; the
    /// <see cref="HttpClient"/> is not disposed by this client.
    /// </summary>
    public IppPrintClient(HttpClient httpClient, IppClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _options = options ?? new IppClientOptions();
        _client = new SharpIppClient(httpClient);
    }

    /// <summary>
    /// Prints a PDF. The printer must be able to render PDF itself (see
    /// <see cref="IppPrinterInfo.SupportsPdf"/>).
    /// </summary>
    /// <exception cref="IppDocumentFormatNotSupportedException">The printer does not accept PDF.</exception>
    /// <exception cref="IppPrintException">The printer refused the job for another reason.</exception>
    /// <exception cref="HttpRequestException">The printer could not be reached.</exception>
    public Task<IppJobResult> PrintPdfAsync(Uri printerUri, byte[] pdf, IppJobOptions? job = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        return PrintAsync(printerUri, new MemoryStream(pdf, writable: false), IppDocumentFormats.Pdf, job, cancellationToken);
    }

    /// <summary>
    /// Prints a single page given as JPEG. This is the way to reach printers that cannot render
    /// PDF: rasterise each PDF page (for example at 300 dpi) and send one job per page.
    /// </summary>
    public Task<IppJobResult> PrintJpegAsync(Uri printerUri, byte[] jpeg, IppJobOptions? job = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jpeg);
        return PrintAsync(printerUri, new MemoryStream(jpeg, writable: false), IppDocumentFormats.Jpeg, job, cancellationToken);
    }

    /// <summary>
    /// Prints a document in any format the printer accepts.
    /// <para/>
    /// The format is never replaced by <c>application/octet-stream</c>: many printers accept a
    /// job under that type and then print garbage because they cannot render the content.
    /// </summary>
    public async Task<IppJobResult> PrintAsync(Uri printerUri, Stream document, string documentFormat, IppJobOptions? job = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(printerUri);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentFormat);

        var request = BuildPrintJobRequest(printerUri, document, documentFormat, job ?? new IppJobOptions(), _options);
        try
        {
            PrintJobResponse response = await _client.PrintJobAsync(request, cancellationToken).ConfigureAwait(false);
            var attrs = response.JobAttributes;
            return new IppJobResult(
                attrs?.JobId ?? 0,
                response.StatusCode is IppStatusCode.SuccessfulOkIgnoredOrSubstitutedAttributes
                    or IppStatusCode.SuccessfulOkConflictingAttributes);
        }
        catch (IppResponseException ex) when (ex.ResponseMessage?.StatusCode == IppStatusCode.ClientErrorDocumentFormatNotSupported)
        {
            IReadOnlyList<string> formats = [];
            try { formats = (await GetPrinterInfoAsync(printerUri, cancellationToken).ConfigureAwait(false)).DocumentFormatsSupported; }
            catch (Exception probe) when (probe is not OperationCanceledException) { /* the refusal is what matters */ }
            throw new IppDocumentFormatNotSupportedException(documentFormat, formats, ex);
        }
        catch (IppResponseException ex)
        {
            var status = ex.ResponseMessage?.StatusCode.ToString() ?? "Unknown";
            throw new IppPrintException($"The printer refused the job: {status}.", status, ex);
        }
    }

    /// <summary>Reads the printer's identity, state and capabilities (IPP Get-Printer-Attributes).</summary>
    /// <exception cref="IppPrintException">The printer refused the request.</exception>
    /// <exception cref="HttpRequestException">The printer could not be reached.</exception>
    public async Task<IppPrinterInfo> GetPrinterInfoAsync(Uri printerUri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(printerUri);
        var request = new GetPrinterAttributesRequest
        {
            OperationAttributes = new GetPrinterAttributesOperationAttributes
            {
                PrinterUri = new IppValue<Uri>(printerUri),
                RequestedAttributes = new IppValue<string[]>(RequestedPrinterAttributes),
            },
        };
        try
        {
            var response = await _client.GetPrinterAttributesAsync(request, cancellationToken).ConfigureAwait(false);
            return IppMapping.ToPrinterInfo(printerUri, response.PrinterAttributes);
        }
        catch (IppResponseException ex)
        {
            var status = ex.ResponseMessage?.StatusCode.ToString() ?? "Unknown";
            throw new IppPrintException($"The printer refused Get-Printer-Attributes: {status}.", status, ex);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _client.Dispose();
        _ownedHttp?.Dispose();
    }

    internal static readonly string[] RequestedPrinterAttributes =
    [
        "printer-uri-supported", "printer-name", "printer-make-and-model", "printer-info", "printer-location",
        "printer-state", "printer-state-reasons", "printer-is-accepting-jobs", "queued-job-count",
        "document-format-supported", "sides-supported", "media-source-supported", "copies-supported",
        "color-supported",
    ];

    internal static PrintJobRequest BuildPrintJobRequest(Uri printerUri, Stream document, string documentFormat, IppJobOptions job, IppClientOptions options)
    {
        if (job.Copies is < 1)
            throw new ArgumentOutOfRangeException(nameof(job), job.Copies, "Copies must be 1 or more.");

        var operation = new PrintJobOperationAttributes
        {
            PrinterUri = new IppValue<Uri>(printerUri),
            DocumentFormat = new IppValue<DocumentFormat>(new DocumentFormat(documentFormat)),
            JobName = new StringWithLanguage(string.IsNullOrWhiteSpace(job.JobName) ? "Document" : job.JobName!),
            IppAttributeFidelity = new IppValue<bool>(job.RequireExactAttributes),
        };
        if (!string.IsNullOrWhiteSpace(options.RequestingUserName))
            operation.RequestingUserName = new StringWithLanguage(options.RequestingUserName!);

        JobTemplateAttributes? template = null;
        if (job.Copies is not null || job.Sides is not null || !string.IsNullOrWhiteSpace(job.MediaSource))
        {
            template = new JobTemplateAttributes();
            if (job.Copies is { } copies)
                template.Copies = new IppValue<int>(copies);
            if (job.Sides is { } sides)
                template.Sides = new IppValue<Sides>(IppMapping.ToSharpIpp(sides));
            if (!string.IsNullOrWhiteSpace(job.MediaSource))
                template.MediaCol = new IppValue<MediaCol>(new MediaCol { MediaSource = new IppValue<MediaSource>(new MediaSource(job.MediaSource!)) });
        }

        return new PrintJobRequest
        {
            OperationAttributes = operation,
            JobTemplateAttributes = template!,
            Document = document,
        };
    }
}
