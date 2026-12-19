namespace YRoute.Printing.Zpl;

/// <summary>Content of a simple product / shelf label. Every field is optional.</summary>
public sealed class ProductLabel
{
    /// <summary>Article number, printed top right.</summary>
    public string? ProductNumber { get; set; }

    /// <summary>Product name, wrapped over up to two lines.</summary>
    public string? Name { get; set; }

    /// <summary>Price, already formatted, for example <c>"12,90 €"</c>.</summary>
    public string? PriceText { get; set; }

    /// <summary>EAN-13 / GTIN-13, 12 or 13 digits.</summary>
    public string? Ean13 { get; set; }

    /// <summary>Content of the QR code, for example a product URL.</summary>
    public string? QrData { get; set; }

    /// <summary>
    /// Builds the ZPL for this label. The layout is designed for a 2:1 label (for example
    /// 50 × 25 mm) and scales with <paramref name="size"/>:
    /// QR code top left, article number, name and price to its right, EAN-13 along the bottom.
    /// </summary>
    public string ToZpl(ZplLabelSize size, int copies = 1)
    {
        ArgumentNullException.ThrowIfNull(size);

        // Reference layout: 400 × 200 dots (50 × 25 mm at 203 dpi).
        double sx = size.WidthDots / 400.0, sy = size.HeightDots / 200.0, s = Math.Min(sx, sy);
        int X(double v) => (int)Math.Round(v * sx);
        int Y(double v) => (int)Math.Round(v * sy);
        int S(double v) => Math.Max(1, (int)Math.Round(v * s));

        var hasQr = !string.IsNullOrWhiteSpace(QrData);
        var textX = hasQr ? X(140) : X(10);
        var textWidth = size.WidthDots - textX - X(10);

        var zpl = new ZplBuilder(size);
        if (hasQr)
            zpl.QrCode(X(10), Y(10), QrData!, magnification: Math.Clamp(S(4), 1, 10));
        if (!string.IsNullOrWhiteSpace(ProductNumber))
            zpl.Text(textX, Y(12), ProductNumber!, S(28), blockWidth: textWidth);
        if (!string.IsNullOrWhiteSpace(Name))
            zpl.Text(textX, Y(46), Name!, S(24), blockWidth: textWidth, maxLines: 2);
        if (!string.IsNullOrWhiteSpace(PriceText))
            zpl.Text(textX, Y(96), PriceText!, S(42), blockWidth: textWidth);
        if (!string.IsNullOrWhiteSpace(Ean13))
            // Bars end at y≈174, the digits underneath at y≈195 — inside the 200-dot label.
            zpl.Ean13(X(10), Y(142), Ean13!, height: S(32), moduleWidth: S(2));

        return zpl.Build(copies);
    }
}
