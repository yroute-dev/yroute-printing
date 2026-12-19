namespace YRoute.Printing.Ipp;

/// <summary>The printer answered, but refused the request.</summary>
public class IppPrintException : Exception
{
    /// <summary>Creates the exception.</summary>
    public IppPrintException(string message, string statusCode, Exception? inner = null)
        : base(message, inner) => StatusCode = statusCode;

    /// <summary>IPP status code name, for example <c>ClientErrorNotAuthorized</c>.</summary>
    public string StatusCode { get; }
}

/// <summary>
/// The printer does not accept the document format, typically a printer that cannot render PDF.
/// Send the pages as images instead (<see cref="IppPrintClient.PrintJpegAsync"/>), in one of
/// <see cref="SupportedFormats"/>.
/// </summary>
public sealed class IppDocumentFormatNotSupportedException : IppPrintException
{
    /// <summary>Creates the exception.</summary>
    public IppDocumentFormatNotSupportedException(string documentFormat, IReadOnlyList<string> supportedFormats, Exception? inner = null)
        : base(BuildMessage(documentFormat, supportedFormats), "ClientErrorDocumentFormatNotSupported", inner)
    {
        DocumentFormat = documentFormat;
        SupportedFormats = supportedFormats;
    }

    /// <summary>The format that was refused.</summary>
    public string DocumentFormat { get; }

    /// <summary>The formats the printer reported; empty if it did not say.</summary>
    public IReadOnlyList<string> SupportedFormats { get; }

    private static string BuildMessage(string format, IReadOnlyList<string> supported)
        => supported.Count > 0
            ? $"The printer does not accept '{format}'. It accepts: {string.Join(", ", supported)}."
            : $"The printer does not accept '{format}'.";
}
