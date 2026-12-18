using System.Diagnostics;
using System.Net.Sockets;

namespace PortHole.App.Services;

public static class LocalPortChecker
{
    public static bool IsValidPort(string? rawPort, out int port)
    {
        if (int.TryParse(rawPort?.Trim(), out port) && port is >= 1024 and <= 65535)
            return true;

        port = 0;
        return false;
    }

    public static async Task<(bool IsOpen, int LatencyMs)> CheckTcpPortAsync(
        string host,
        int port,
        int timeoutMs = 1500,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        using var client = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);

        try
        {
            await client.ConnectAsync(host, port, cts.Token);
            sw.Stop();
            return (true, (int)sw.ElapsedMilliseconds);
        }
        catch
        {
            return (false, -1);
        }
    }
}
