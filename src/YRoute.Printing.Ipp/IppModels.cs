namespace YRoute.Printing.Ipp;

/// <summary>How pages are placed on the sheet (IPP <c>sides</c>).</summary>
public enum IppSides
{
    /// <summary>Print on one side only (<c>one-sided</c>).</summary>
    OneSided,

    /// <summary>Duplex, flipped on the long edge — the usual setting for portrait documents (<c>two-sided-long-edge</c>).</summary>
    TwoSidedLongEdge,

    /// <summary>Duplex, flipped on the short edge — the usual setting for landscape documents (<c>two-sided-short-edge</c>).</summary>
    TwoSidedShortEdge,
}

/// <summary>Settings for one print job. Everything left <c>null</c> uses the printer's default.</summary>
public sealed class IppJobOptions
{
    /// <summary>Name of the job as shown in the printer's queue. Defaults to <c>"Document"</c>.</summary>
    public string? JobName { get; set; }

    /// <summary>Number of copies (IPP <c>copies</c>), 1 or more.</summary>
    public int? Copies { get; set; }

    /// <summary>One-sided or duplex (IPP <c>sides</c>).</summary>
    public IppSides? Sides { get; set; }

    /// <summary>
    /// Input tray as an IPP keyword, for example <c>"auto"</c>, <c>"main"</c>, <c>"tray-1"</c>,
    /// <c>"tray-2"</c> or <c>"manual"</c>. Sent as <c>media-col/media-source</c>. The values a
    /// printer accepts are in <see cref="IppPrinterInfo.MediaSourcesSupported"/>.
    /// </summary>
    public string? MediaSource { get; set; }

    /// <summary>
    /// When <c>true</c>, the printer must reject the job if it cannot honour every attribute
    /// (IPP <c>ipp-attribute-fidelity</c>). When <c>false</c> (default), it substitutes its own
    /// defaults and reports this in <see cref="IppJobResult.AttributesSubstituted"/>.
    /// </summary>
    public bool RequireExactAttributes { get; set; }
}

/// <summary>Settings for the connection to a printer.</summary>
public sealed class IppClientOptions
{
    /// <summary>
    /// Accept any TLS certificate for <c>ipps://</c>. Office printers almost always use a
    /// self-signed certificate, so IPPS fails without this. Off by default: switch it on
    /// deliberately, and only for printers on a network you trust.
    /// </summary>
    public bool AcceptUntrustedCertificates { get; set; }

    /// <summary>Timeout for one request to the printer. Default 60 seconds.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Sent as <c>requesting-user-name</c>; some printers show it or use it for accounting.</summary>
    public string? RequestingUserName { get; set; }
}

/// <summary>What the printer reported when it accepted the job.</summary>
/// <param name="JobId">Job id assigned by the printer.</param>
/// <param name="AttributesSubstituted">
/// <c>true</c> if the printer accepted the job but ignored or replaced some of the requested
/// attributes (for example duplex on a printer without a duplex unit).
/// </param>
public sealed record IppJobResult(int JobId, bool AttributesSubstituted);

/// <summary>A printer's identity, state and capabilities as reported over IPP.</summary>
public sealed record IppPrinterInfo
{
    /// <summary>The URI that answered. Use this to print.</summary>
    public required Uri Uri { get; init; }

    /// <summary>Host name or IP address.</summary>
    public required string Host { get; init; }

    /// <summary>Printer name, or the make and model if the printer has no name.</summary>
    public string? Name { get; init; }

    /// <summary>Make and model, for example <c>"Brother MFC-L8690CDW series"</c>.</summary>
    public string? MakeAndModel { get; init; }

    /// <summary>Location text configured on the printer.</summary>
    public string? Location { get; init; }

    /// <summary><c>idle</c>, <c>processing</c> or <c>stopped</c>.</summary>
    public string? State { get; init; }

    /// <summary>IPP state reasons, for example <c>media-empty</c> or <c>toner-low</c>.</summary>
    public IReadOnlyList<string> StateReasons { get; init; } = [];

    /// <summary>Whether the printer currently accepts jobs.</summary>
    public bool? IsAcceptingJobs { get; init; }

    /// <summary>Jobs waiting in the printer's queue.</summary>
    public int? QueuedJobs { get; init; }

    /// <summary>All URIs the printer says it can be reached at (<c>printer-uri-supported</c>).</summary>
    public IReadOnlyList<Uri> SupportedUris { get; init; } = [];

    /// <summary>MIME types the printer can render, for example <c>application/pdf</c>, <c>image/jpeg</c>.</summary>
    public IReadOnlyList<string> DocumentFormatsSupported { get; init; } = [];

    /// <summary>Duplex modes the printer supports.</summary>
    public IReadOnlyList<IppSides> SidesSupported { get; init; } = [];

    /// <summary>Input tray keywords the printer supports, for <see cref="IppJobOptions.MediaSource"/>.</summary>
    public IReadOnlyList<string> MediaSourcesSupported { get; init; } = [];

    /// <summary>Highest number of copies the printer accepts, if it reported one.</summary>
    public int? MaxCopies { get; init; }

    /// <summary>Whether the printer prints in colour.</summary>
    public bool? ColorSupported { get; init; }

    /// <summary><c>true</c> if the printer lists <c>application/pdf</c>.</summary>
    public bool SupportsPdf => DocumentFormatsSupported.Contains(IppDocumentFormats.Pdf, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Common IPP document formats (MIME types).</summary>
public static class IppDocumentFormats
{
    /// <summary><c>application/pdf</c></summary>
    public const string Pdf = "application/pdf";

    /// <summary><c>image/jpeg</c> — one page per job; supported by almost every IPP printer.</summary>
    public const string Jpeg = "image/jpeg";

    /// <summary><c>image/pwg-raster</c></summary>
    public const string PwgRaster = "image/pwg-raster";

    /// <summary><c>image/urf</c> (Apple raster)</summary>
    public const string Urf = "image/urf";
}
