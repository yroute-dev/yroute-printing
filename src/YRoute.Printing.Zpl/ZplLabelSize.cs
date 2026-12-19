namespace YRoute.Printing.Zpl;

/// <summary>Converts millimetres to printer dots.</summary>
public static class ZplUnits
{
    /// <summary>Dots for <paramref name="mm"/> at <paramref name="dpi"/>, rounded.</summary>
    public static int MmToDots(double mm, int dpi) => (int)Math.Round(mm * dpi / 25.4, MidpointRounding.AwayFromZero);
}

/// <summary>Label size in millimetres at a given printer resolution.</summary>
/// <param name="WidthMm">Label width.</param>
/// <param name="HeightMm">Label height (length in feed direction).</param>
/// <param name="Dpi">Printer resolution: 203 (8 dots/mm) or 300 (12 dots/mm) for most label printers.</param>
public sealed record ZplLabelSize(double WidthMm, double HeightMm, int Dpi)
{
    /// <summary>Width in dots.</summary>
    public int WidthDots => ZplUnits.MmToDots(WidthMm, Dpi);

    /// <summary>Height in dots.</summary>
    public int HeightDots => ZplUnits.MmToDots(HeightMm, Dpi);

    /// <summary>A size given directly in dots (no millimetre conversion).</summary>
    public static ZplLabelSize FromDots(int widthDots, int heightDots, int dpi = 203)
        => new(widthDots * 25.4 / dpi, heightDots * 25.4 / dpi, dpi);
}

/// <summary>Resolutions of common Godex desktop printers.</summary>
public static class GodexDpi
{
    /// <summary>Godex G500: 203 dpi.</summary>
    public const int G500 = 203;

    /// <summary>Godex G530: 300 dpi.</summary>
    public const int G530 = 300;
}
