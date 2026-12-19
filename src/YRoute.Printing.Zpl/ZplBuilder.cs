using System.Globalization;
using System.Text;

namespace YRoute.Printing.Zpl;

/// <summary>Error correction level of a QR code.</summary>
public enum QrErrorCorrection
{
    /// <summary>About 7 % of the code may be damaged (smallest code).</summary>
    Low,
    /// <summary>About 15 % (default).</summary>
    Medium,
    /// <summary>About 25 %.</summary>
    Quartile,
    /// <summary>About 30 % (largest code).</summary>
    High,
}

/// <summary>
/// Builds one ZPL label. Coordinates and sizes are in printer dots (see <see cref="ZplUnits"/>).
/// <para/>
/// Text is sent as UTF-8 (<c>^CI28</c>), so umlauts and € work on printers that support it.
/// ZPL control characters in field data (<c>^</c>, <c>~</c>) are hex-escaped with <c>^FH</c>,
/// not dropped.
/// </summary>
/// <example>
/// <code>
/// var zpl = new ZplBuilder(widthDots: 400, heightDots: 200)
///     .Text(10, 10, "Hello €", fontHeight: 30)
///     .QrCode(10, 50, "https://example.com")
///     .Ean13(150, 60, "400638133393")
///     .Build(copies: 2);
/// </code>
/// </example>
public sealed class ZplBuilder
{
    private const char HexIndicator = '_';
    private readonly StringBuilder _sb = new();

    /// <summary>Starts a label of the given size in dots.</summary>
    /// <param name="widthDots">Print width (<c>^PW</c>).</param>
    /// <param name="heightDots">Label length (<c>^LL</c>).</param>
    public ZplBuilder(int widthDots, int heightDots)
    {
        if (widthDots <= 0) throw new ArgumentOutOfRangeException(nameof(widthDots));
        if (heightDots <= 0) throw new ArgumentOutOfRangeException(nameof(heightDots));
        WidthDots = widthDots;
        HeightDots = heightDots;
        _sb.Append("^XA^CI28");
        Append($"^PW{widthDots}^LL{heightDots}^LH0,0");
    }

    /// <summary>Starts a label of <paramref name="size"/>.</summary>
    public ZplBuilder(ZplLabelSize size) : this(size.WidthDots, size.HeightDots) { }

    /// <summary>Print width in dots.</summary>
    public int WidthDots { get; }

    /// <summary>Label length in dots.</summary>
    public int HeightDots { get; }

    /// <summary>
    /// Writes text with the scalable font 0. With <paramref name="blockWidth"/> the text wraps
    /// inside a block of that width over at most <paramref name="maxLines"/> lines.
    /// </summary>
    public ZplBuilder Text(int x, int y, string text, int fontHeight, int? fontWidth = null, int? blockWidth = null, int maxLines = 1)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (fontHeight <= 0) throw new ArgumentOutOfRangeException(nameof(fontHeight));
        Append($"^FO{x},{y}^A0N,{fontHeight},{fontWidth ?? fontHeight}");
        if (blockWidth is { } w)
            Append($"^FB{w},{Math.Max(1, maxLines)},0,L,0");
        return Field(text);
    }

    /// <summary>Draws a QR code. <paramref name="magnification"/> is the size of one module in dots (1–10).</summary>
    public ZplBuilder QrCode(int x, int y, string data, int magnification = 4, QrErrorCorrection errorCorrection = QrErrorCorrection.Medium)
    {
        ArgumentException.ThrowIfNullOrEmpty(data);
        if (magnification is < 1 or > 10) throw new ArgumentOutOfRangeException(nameof(magnification));
        var level = errorCorrection switch
        {
            QrErrorCorrection.Low => 'L',
            QrErrorCorrection.Quartile => 'Q',
            QrErrorCorrection.High => 'H',
            _ => 'M',
        };
        Append($"^FO{x},{y}^BQN,2,{magnification}");
        // "<level>A," = error correction level, automatic input mode.
        return Field($"{level}A,{data}");
    }

    /// <summary>
    /// Draws an EAN-13 barcode with the digits underneath. Pass 12 digits (the printer adds the
    /// check digit) or 13 digits (the check digit is verified).
    /// </summary>
    /// <exception cref="ArgumentException">Not 12/13 digits, or the 13th digit is not the correct check digit.</exception>
    public ZplBuilder Ean13(int x, int y, string digits, int height = 50, int moduleWidth = 2)
    {
        var payload = Gtin.ToEan13Payload(digits);
        Append($"^FO{x},{y}^BY{moduleWidth}^BEN,{height},Y,N");
        return Field(payload);
    }

    /// <summary>Draws a Code 128 barcode with the text underneath.</summary>
    public ZplBuilder Code128(int x, int y, string data, int height = 50, int moduleWidth = 2)
    {
        ArgumentException.ThrowIfNullOrEmpty(data);
        Append($"^FO{x},{y}^BY{moduleWidth}^BCN,{height},Y,N,N");
        return Field(data);
    }

    /// <summary>Draws a rectangle, or a line if one side equals <paramref name="thickness"/>.</summary>
    public ZplBuilder Box(int x, int y, int width, int height, int thickness = 2)
    {
        Append($"^FO{x},{y}^GB{width},{height},{thickness}^FS");
        return this;
    }

    /// <summary>
    /// Appends raw ZPL, for commands this builder does not cover. Nothing is escaped.
    /// </summary>
    public ZplBuilder Raw(string zpl)
    {
        _sb.Append(zpl);
        return this;
    }

    /// <summary>Finishes the label and returns the ZPL.</summary>
    /// <param name="copies">Number of labels to print (<c>^PQ</c>).</param>
    public string Build(int copies = 1)
    {
        if (copies < 1) throw new ArgumentOutOfRangeException(nameof(copies));
        return _sb.ToString() + $"^PQ{copies}^XZ";
    }

    private ZplBuilder Field(string value)
    {
        if (value.IndexOfAny(['^', '~', HexIndicator]) >= 0)
        {
            _sb.Append("^FH").Append(HexIndicator).Append("^FD");
            foreach (var c in value)
            {
                if (c is '^' or '~' or HexIndicator)
                    _sb.Append(HexIndicator).Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
                else
                    _sb.Append(c);
            }
        }
        else
        {
            _sb.Append("^FD").Append(value);
        }
        _sb.Append("^FS");
        return this;
    }

    private void Append(FormattableString s) => _sb.Append(s.ToString(CultureInfo.InvariantCulture));
}

internal static class Gtin
{
    public static string ToEan13Payload(string? digits)
    {
        var d = new string((digits ?? "").Where(char.IsAsciiDigit).ToArray());
        if (d.Length != (digits ?? "").Trim().Length || d.Length is not (12 or 13))
            throw new ArgumentException("An EAN-13 needs exactly 12 or 13 digits.", nameof(digits));
        if (d.Length == 13 && d[12] - '0' != CheckDigit(d[..12]))
            throw new ArgumentException($"'{d}' has a wrong check digit; expected {CheckDigit(d[..12])}.", nameof(digits));
        return d[..12];
    }

    public static int CheckDigit(string twelve)
    {
        var sum = 0;
        for (var i = 0; i < 12; i++)
            sum += (twelve[i] - '0') * (i % 2 == 0 ? 1 : 3);
        return (10 - sum % 10) % 10;
    }
}
