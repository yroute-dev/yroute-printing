# YRoute.Printing.Zpl

Build **ZPL** labels — text, QR code, EAN-13, Code 128, boxes — and send them to Zebra or ZPL-compatible label printers such as **Godex**, over **TCP port 9100** or a **Windows print queue (USB)**. No native libraries, no dependencies. net8.0 and net10.0.

```
dotnet add package YRoute.Printing.Zpl
```

## Print a product label

```csharp
using YRoute.Printing.Zpl;

var printer = ZplPrinter.ForNetwork("192.168.1.50");         // LAN printer, RAW port 9100
var size    = new ZplLabelSize(50, 25, GodexDpi.G530);       // 50 × 25 mm at 300 dpi

await printer.PrintAsync(new ProductLabel
{
    ProductNumber = "A-1001",
    Name          = "Pellets Premium 15 kg",
    PriceText     = "6,90 €",
    Ean13         = "4006381333931",
    QrData        = "https://example.com/p/A-1001",
}, size, copies: 2);
```

`ProductLabel` lays out a QR code, article number, name (two lines), price and EAN-13 on a 2:1 label and scales to any size and resolution.

## Your own layout

```csharp
var zpl = new ZplBuilder(new ZplLabelSize(100, 50, 203))
    .Text(20, 20, "Lieferschein 4711", fontHeight: 40)
    .Box(20, 70, 760, 2)
    .Code128(20, 90, "LS-4711", height: 80)
    .QrCode(600, 90, "https://example.com/ls/4711", magnification: 5)
    .Build(copies: 1);

await printer.PrintAsync(zpl);
```

Coordinates are in printer dots; `ZplUnits.MmToDots(mm, dpi)` converts. Text is sent as UTF-8 (`^CI28`); ZPL control characters in text (`^`, `~`) are hex-escaped, not dropped. `Raw(...)` appends any other ZPL command.

## USB printers on Windows

Install the printer (its own driver or Windows' "Generic / Text Only" driver) and send to its queue in RAW mode:

```csharp
foreach (var name in WindowsRawQueueTransport.InstalledQueues())
    Console.WriteLine(name);

var printer = ZplPrinter.ForWindowsQueue("Godex G530");
```

## Godex printers

Godex printers speak their own language (EZPL) and emulate ZPL. Make sure ZPL emulation is active — set it in GoLabel or on the printer's menu — otherwise the printer prints the commands as text or nothing at all.

Mind the resolution: the G500 has 203 dpi, the G530 300 dpi. A layout made in dots for one prints at a different size on the other; give sizes in millimetres with `ZplLabelSize` and the right `Dpi`.

## Other transports

Implement `IZplTransport` (one method, `SendAsync(ReadOnlyMemory<byte>)`) for Bluetooth, serial or anything else.

## License

MIT
