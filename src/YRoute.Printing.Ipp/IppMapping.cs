using SharpIpp.Protocol.Models;

namespace YRoute.Printing.Ipp;

internal static class IppMapping
{
    public static Sides ToSharpIpp(IppSides sides) => sides switch
    {
        IppSides.OneSided => Sides.OneSided,
        IppSides.TwoSidedLongEdge => Sides.TwoSidedLongEdge,
        IppSides.TwoSidedShortEdge => Sides.TwoSidedShortEdge,
        _ => throw new ArgumentOutOfRangeException(nameof(sides), sides, null),
    };

    public static IppSides? FromKeyword(string? keyword) => keyword switch
    {
        "one-sided" => IppSides.OneSided,
        "two-sided-long-edge" => IppSides.TwoSidedLongEdge,
        "two-sided-short-edge" => IppSides.TwoSidedShortEdge,
        _ => null,
    };

    public static IppPrinterInfo ToPrinterInfo(Uri askedUri, PrinterDescriptionAttributes? a)
    {
        if (a is null)
            return new IppPrinterInfo { Uri = askedUri, Host = askedUri.Host };

        var makeAndModel = Text(a.PrinterMakeAndModel);
        return new IppPrinterInfo
        {
            Uri = askedUri,
            Host = askedUri.Host,
            Name = Text(a.PrinterName) ?? Text(a.PrinterInfo) ?? makeAndModel,
            MakeAndModel = makeAndModel,
            Location = Text(a.PrinterLocation),
            State = Value(a.PrinterState)?.ToString().ToLowerInvariant(),
            StateReasons = Values(a.PrinterStateReasons).Select(r => r.Value).Where(r => !string.IsNullOrEmpty(r) && r != "none").ToList(),
            IsAcceptingJobs = Value(a.PrinterIsAcceptingJobs),
            QueuedJobs = Value(a.QueuedJobCount),
            SupportedUris = Values(a.PrinterUriSupported).ToList(),
            DocumentFormatsSupported = Values(a.DocumentFormatSupported).Select(f => f.Value).Where(f => !string.IsNullOrEmpty(f)).ToList(),
            SidesSupported = Values(a.SidesSupported).Select(s => FromKeyword(s.Value)).OfType<IppSides>().ToList(),
            MediaSourcesSupported = Values(a.MediaSourceSupported).Select(s => s.Value).Where(s => !string.IsNullOrEmpty(s)).ToList(),
            MaxCopies = Value(a.CopiesSupported)?.Upper,
            ColorSupported = Value(a.ColorSupported),
        };
    }

    private static string? Text(StringWithLanguage? s)
        => s is { IsValue: true } v && !string.IsNullOrWhiteSpace(v.Value) ? v.Value : null;

    private static T? Value<T>(IppValue<T>? v) where T : struct
        => v is { IsValue: true } x ? x.Value : null;

    private static IEnumerable<T> Values<T>(IppValue<T[]>? v)
        => v is { IsValue: true } x && x.Value is { } arr ? arr : [];
}
