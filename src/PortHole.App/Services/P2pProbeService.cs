using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace PortHole.App.Services;

/// <summary>
/// Discovers external IP:port via STUN (RFC 5389) and verifies whether direct P2P reachability is viable.
/// </summary>
public sealed class P2pProbeService
{
    private static readonly (string Host, int Port)[] StunServers =
    {
        ("stun.l.google.com", 19302),
        ("stun1.l.google.com", 19302),
        ("stun.cloudflare.com", 3478)
    };

    public async Task<(bool Success, string? PublicIp, int? MappedPort)> TryDiscoverPublicEndpointAsync(
        CancellationToken ct = default)
    {
        foreach (var (host, port) in StunServers)
        {
            try
            {
                using var udp = new UdpClient(0);
                udp.Client.ReceiveTimeout = 2000;

                var request = BuildStunBindingRequest();
                await udp.SendAsync(request, request.Length, host, port);

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(2000);

                var resp = await udp.ReceiveAsync(cts.Token);
                var parsed = ParseXorMappedAddress(resp.Buffer);
                if (parsed is not null)
                    return (true, parsed.Value.Address.ToString(), parsed.Value.Port);
            }
            catch
            {
                // Try next STUN server
            }
        }

        return (false, null, null);
    }

    public async Task<bool> CheckDirectTcpReachabilityAsync(
        string publicIp,
        int port,
        CancellationToken ct = default)
    {
        var (isOpen, _) = await LocalPortChecker.CheckTcpPortAsync(publicIp, port, 1200, ct);
        return isOpen;
    }

    private static byte[] BuildStunBindingRequest()
    {
        var msg = new byte[20];
        msg[0] = 0x00; msg[1] = 0x01; // Binding Request
        msg[2] = 0x00; msg[3] = 0x00; // Length = 0
        // Magic Cookie: 0x2112A442
        msg[4] = 0x21; msg[5] = 0x12; msg[6] = 0xA4; msg[7] = 0x42;
        RandomNumberGenerator.Fill(msg.AsSpan(8, 12)); // Transaction ID
        return msg;
    }

    private static IPEndPoint? ParseXorMappedAddress(byte[] data)
    {
        if (data.Length < 20) return null;
        int offset = 20;
        while (offset + 4 <= data.Length)
        {
            int attrType = (data[offset] << 8) | data[offset + 1];
            int attrLen = (data[offset + 2] << 8) | data[offset + 3];
            offset += 4;
            if (offset + attrLen > data.Length) break;

            // XOR-MAPPED-ADDRESS (0x0020) IPv4
            if (attrType == 0x0020 && attrLen >= 8 && data[offset + 1] == 0x01)
            {
                int port = ((data[offset + 2] << 8) | data[offset + 3]) ^ 0x2112;
                byte[] ip =
                {
                    (byte)(data[offset + 4] ^ 0x21),
                    (byte)(data[offset + 5] ^ 0x12),
                    (byte)(data[offset + 6] ^ 0xA4),
                    (byte)(data[offset + 7] ^ 0x42)
                };
                return new IPEndPoint(new IPAddress(ip), port);
            }

            offset += attrLen;
            if (attrLen % 4 != 0) offset += 4 - (attrLen % 4);
        }
        return null;
    }
}
