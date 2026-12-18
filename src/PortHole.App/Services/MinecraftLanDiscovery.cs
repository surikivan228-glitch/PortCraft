using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using PortHole.App.Models;

namespace PortHole.App.Services;

/// <summary>
/// Listens for standard Minecraft Java Edition LAN multicast broadcasts (224.0.2.60:4445).
/// Broadcast format: [MOTD]World Name[/MOTD][AD]54321[/AD]
/// </summary>
public sealed partial class MinecraftLanDiscovery
{
    private const string MulticastAddress = "224.0.2.60";
    private const int MulticastPort = 4445;

    [GeneratedRegex(@"\[MOTD\](.*?)\[/MOTD\]", RegexOptions.Singleline)]
    private static partial Regex MotdRegex();

    [GeneratedRegex(@"\[AD\](\d{1,5})\[/AD\]")]
    private static partial Regex PortRegex();

    public async Task<LanWorld?> DiscoverAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        using var udp = new UdpClient();
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, MulticastPort));

        var multicastIp = IPAddress.Parse(MulticastAddress);
        udp.JoinMulticastGroup(multicastIp);

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(timeout);

        try
        {
            while (!linkedCts.Token.IsCancellationRequested)
            {
                var result = await udp.ReceiveAsync(linkedCts.Token);
                var payload = Encoding.UTF8.GetString(result.Buffer);
                var portMatch = PortRegex().Match(payload);
                if (!portMatch.Success) continue;

                if (!int.TryParse(portMatch.Groups[1].Value, out var port) || port is < 1 or > 65535)
                    continue;

                var motdMatch = MotdRegex().Match(payload);
                var motd = motdMatch.Success ? motdMatch.Groups[1].Value.Trim() : "Minecraft LAN";

                return new LanWorld(motd, port, result.RemoteEndPoint.Address.ToString(), DateTime.Now);
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            try { udp.DropMulticastGroup(multicastIp); } catch { }
        }

        return null;
    }
}
