# YRoute.Printing

Two small .NET libraries for business printing:

| Package | What it does |
|---|---|
| [YRoute.Printing.Ipp](src/YRoute.Printing.Ipp/README.md) | Send PDF/JPEG to office printers over IPP/IPPS with copies, duplex and tray; read printer capabilities; find printers on the LAN. |
| [YRoute.Printing.Zpl](src/YRoute.Printing.Zpl/README.md) | Build ZPL labels (text, QR, EAN-13, Code 128) and send them to Zebra/Godex printers over TCP 9100 or a Windows USB queue. |

They are independent: a label-only app does not pull in the IPP stack.

## Build and test

```
dotnet test YRoute.Printing.slnx
dotnet pack YRoute.Printing.slnx -c Release -o artifacts
```

The IPP tests run the client against SharpIppServer in-process, so they check the real IPP encoding without a printer.

## Release

Push a tag `v1.2.3` (or `v1.2.3-preview.1`); the `release` workflow tests, packs with that version and pushes to nuget.org. It signs in through nuget.org trusted publishing (policy for `release.yml`), so no API key is stored.

## License

MIT — see [LICENSE](LICENSE).
