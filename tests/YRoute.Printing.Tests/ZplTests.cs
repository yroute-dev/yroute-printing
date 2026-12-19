using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using YRoute.Printing.Zpl;

namespace YRoute.Printing.Tests;

public class ZplTests
{
    [Fact]
    public void Builder_produces_expected_label()
    {
        var zpl = new ZplBuilder(400, 200)
            .Text(10, 20, "Hallo", 30)
            .QrCode(10, 60, "https://example.com", 4, QrErrorCorrection.Low)
            .Ean13(150, 60, "400638133393")
            .Build(copies: 2);

        Assert.Equal(
            "^XA^CI28^PW400^LL200^LH0,0" +
            "^FO10,20^A0N,30,30^FDHallo^FS" +
            "^FO10,60^BQN,2,4^FDLA,https://example.com^FS" +
            "^FO150,60^BY2^BEN,50,Y,N^FD400638133393^FS" +
            "^PQ2^XZ",
            zpl);
    }

    [Fact]
    public void Control_characters_are_hex_escaped_not_dropped()
    {
        var zpl = new ZplBuilder(400, 200).Text(0, 0, "a^b~c_d €", 20).Build();
        Assert.Contains("^FH_^FDa_5Eb_7Ec_5Fd €^FS", zpl);
    }

    [Fact]
    public void Ean13_accepts_valid_13_digits_and_sends_12()
    {
        var zpl = new ZplBuilder(400, 200).Ean13(0, 0, "4006381333931").Build();
        Assert.Contains("^FD400638133393^FS", zpl);
    }

    [Theory]
    [InlineData("4006381333932")]  // wrong check digit
    [InlineData("12345")]
    [InlineData("40063813339a1")]
    public void Ean13_rejects_invalid_input(string digits)
        => Assert.Throws<ArgumentException>(() => new ZplBuilder(400, 200).Ean13(0, 0, digits));

    [Theory]
    [InlineData(25, 203, 200)]
    [InlineData(50, 203, 400)]
    [InlineData(50, 300, 591)]
    [InlineData(25, 300, 295)]
    public void Millimetres_to_dots(double mm, int dpi, int dots)
        => Assert.Equal(dots, ZplUnits.MmToDots(mm, dpi));

    [Theory]
    [InlineData(203)]
    [InlineData(300)]
    public void Product_label_stays_inside_the_label(int dpi)
    {
        var size = new ZplLabelSize(50, 25, dpi);
        var zpl = new ProductLabel
        {
            ProductNumber = "A-1001",
            Name = "Pellets Premium 15 kg Sack",
            PriceText = "6,90 €",
            Ean13 = "4006381333931",
            QrData = "https://example.com/p/A-1001",
        }.ToZpl(size);

        Assert.StartsWith($"^XA^CI28^PW{size.WidthDots}^LL{size.HeightDots}", zpl);
        foreach (Match m in Regex.Matches(zpl, @"\^FO(\d+),(\d+)"))
        {
            Assert.InRange(int.Parse(m.Groups[1].Value), 0, size.WidthDots - 1);
            Assert.InRange(int.Parse(m.Groups[2].Value), 0, size.HeightDots - 1);
        }

        // EAN: bars plus the human-readable line (about 2/3 of the bar height) must end on the label.
        var ean = Regex.Match(zpl, @"\^FO\d+,(\d+)\^BY\d+\^BEN,(\d+)");
        var bottom = int.Parse(ean.Groups[1].Value) + int.Parse(ean.Groups[2].Value) * 5 / 3;
        Assert.True(bottom <= size.HeightDots, $"EAN ends at {bottom}, label is {size.HeightDots} dots high.");
    }

    [Fact]
    public void Product_label_without_qr_moves_text_left()
    {
        var zpl = new ProductLabel { Name = "X" }.ToZpl(new ZplLabelSize(50, 25, 203));
        Assert.Contains("^FO10,46^A0N,24,24", zpl);
        Assert.DoesNotContain("^BQN", zpl);
    }

    [Fact]
    public async Task Tcp_transport_delivers_utf8_bytes()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var receive = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync();
            using var ms = new MemoryStream();
            await socket.GetStream().CopyToAsync(ms);
            return Encoding.UTF8.GetString(ms.ToArray());
        });

        await ZplPrinter.ForNetwork("127.0.0.1", port).PrintAsync("^XA^FDPreis 1,49 €^FS^XZ");

        Assert.Equal("^XA^FDPreis 1,49 €^FS^XZ", await receive.WaitAsync(TimeSpan.FromSeconds(5)));
        listener.Stop();
    }

    [Fact]
    public async Task Tcp_transport_times_out_on_unreachable_host()
    {
        // 192.0.2.0/24 is TEST-NET-1 (RFC 5737): never routed.
        var printer = ZplPrinter.ForNetwork("192.0.2.1", timeout: TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<Exception>(() => printer.PrintAsync("^XA^XZ"));
    }
}
