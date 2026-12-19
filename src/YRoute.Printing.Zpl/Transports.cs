using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace YRoute.Printing.Zpl;

/// <summary>Delivers raw printer bytes to a device.</summary>
public interface IZplTransport
{
    /// <summary>Sends <paramref name="data"/> unchanged to the printer.</summary>
    Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);
}

/// <summary>
/// Sends to a network printer on its RAW port (JetDirect, usually 9100). This is how a Godex or
/// Zebra printer with a LAN port is reached; it works from Windows, Android, iOS, macOS and Linux.
/// </summary>
public sealed class TcpZplTransport : IZplTransport
{
    /// <summary>Creates the transport.</summary>
    /// <param name="host">IP address or host name of the printer.</param>
    /// <param name="port">RAW port, 9100 by default.</param>
    /// <param name="timeout">Timeout for connecting and sending. Default 10 seconds.</param>
    public TcpZplTransport(string host, int port = 9100, TimeSpan? timeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (port is <= 0 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        Host = host;
        Port = port;
        Timeout = timeout ?? TimeSpan.FromSeconds(10);
    }

    /// <summary>Printer host.</summary>
    public string Host { get; }

    /// <summary>RAW port.</summary>
    public int Port { get; }

    /// <summary>Timeout for connecting and sending.</summary>
    public TimeSpan Timeout { get; }

    /// <inheritdoc />
    public async Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(Timeout);
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(Host, Port, cts.Token).ConfigureAwait(false);
            var stream = client.GetStream();
            await stream.WriteAsync(data, cts.Token).ConfigureAwait(false);
            await stream.FlushAsync(cts.Token).ConfigureAwait(false);
            client.Client.Shutdown(SocketShutdown.Send);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The printer at {Host}:{Port} did not respond within {Timeout.TotalSeconds:0} s.");
        }
    }
}

/// <summary>
/// Sends to a Windows print queue in RAW mode: the spooler passes the bytes to the printer
/// unchanged. Use this for a label printer attached by USB. The queue can use the printer's
/// own driver or the built-in "Generic / Text Only" driver; either way the data bypasses the
/// driver because the job is RAW.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsRawQueueTransport : IZplTransport
{
    /// <summary>Creates the transport for the queue named <paramref name="queueName"/>.</summary>
    public WindowsRawQueueTransport(string queueName, string documentName = "Label")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);
        QueueName = queueName;
        DocumentName = documentName;
    }

    /// <summary>Name of the Windows print queue, as shown in Settings › Printers.</summary>
    public string QueueName { get; }

    /// <summary>Document name shown in the queue.</summary>
    public string DocumentName { get; }

    /// <summary>Names of all installed local and connected print queues.</summary>
    public static IReadOnlyList<string> InstalledQueues()
    {
        const uint flags = PRINTER_ENUM_LOCAL | PRINTER_ENUM_CONNECTIONS;
        EnumPrinters(flags, null, 4, IntPtr.Zero, 0, out var needed, out _);
        if (needed == 0) return [];
        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!EnumPrinters(flags, null, 4, buffer, needed, out _, out var returned))
                return [];
            var result = new List<string>((int)returned);
            var size = Marshal.SizeOf<PRINTER_INFO_4>();
            for (var i = 0; i < returned; i++)
            {
                var info = Marshal.PtrToStructure<PRINTER_INFO_4>(buffer + i * size);
                if (!string.IsNullOrWhiteSpace(info.pPrinterName)) result.Add(info.pPrinterName);
            }
            return result;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <inheritdoc />
    public Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        var bytes = data.ToArray();
        return Task.Run(() => Send(bytes), cancellationToken);
    }

    private void Send(byte[] bytes)
    {
        if (!OpenPrinter(QueueName, out var printer, IntPtr.Zero))
            throw new InvalidOperationException($"Print queue '{QueueName}' could not be opened (Win32 error {Marshal.GetLastWin32Error()}).");
        try
        {
            var doc = new DOC_INFO_1 { pDocName = DocumentName, pDataType = "RAW" };
            if (StartDocPrinter(printer, 1, ref doc) == 0)
                throw new InvalidOperationException($"Print job could not be started (Win32 error {Marshal.GetLastWin32Error()}).");
            try
            {
                if (!StartPagePrinter(printer))
                    throw new InvalidOperationException($"Print page could not be started (Win32 error {Marshal.GetLastWin32Error()}).");
                var buffer = Marshal.AllocHGlobal(bytes.Length);
                try
                {
                    Marshal.Copy(bytes, 0, buffer, bytes.Length);
                    if (!WritePrinter(printer, buffer, bytes.Length, out var written) || written != bytes.Length)
                        throw new InvalidOperationException($"Only {written} of {bytes.Length} bytes were written (Win32 error {Marshal.GetLastWin32Error()}).");
                }
                finally { Marshal.FreeHGlobal(buffer); }
                EndPagePrinter(printer);
            }
            finally { EndDocPrinter(printer); }
        }
        finally { ClosePrinter(printer); }
    }

    private const uint PRINTER_ENUM_LOCAL = 0x00000002;
    private const uint PRINTER_ENUM_CONNECTIONS = 0x00000004;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DOC_INFO_1
    {
        public string? pDocName;
        public string? pOutputFile;
        public string? pDataType;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PRINTER_INFO_4
    {
        public string pPrinterName;
        public string? pServerName;
        public uint Attributes;
    }

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "OpenPrinterW")]
    private static extern bool OpenPrinter(string printerName, out IntPtr printer, IntPtr defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "StartDocPrinterW")]
    private static extern int StartDocPrinter(IntPtr printer, int level, ref DOC_INFO_1 docInfo);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr printer, IntPtr bytes, int count, out int written);

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "EnumPrintersW")]
    private static extern bool EnumPrinters(uint flags, string? name, uint level, IntPtr printerEnum, uint bufferSize, out uint needed, out uint returned);
}
