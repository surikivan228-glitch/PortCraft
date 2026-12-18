namespace PortHole.App.Models;

public enum ConnectionMode
{
    AutoP2pThenRelay,
    RelayOnly
}

public enum TunnelState
{
    Idle,
    CheckingPort,
    ConnectingP2p,
    ConnectingRelay,
    Online,
    Reconnecting,
    Error
}

public sealed class AppSettings
{
    public string ServerHost { get; set; } = string.Empty;
    public int FrpServerPort { get; set; } = 7000;
    public string ApiBaseUrl { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string FrpcExecutablePath { get; set; } = "frpc.exe";
    public string HostName { get; set; } = "Хозяин";
    public string RoomName { get; set; } = "Моя комната";
    public int MaxPlayers { get; set; } = 8;
    public bool VerifyTlsCertificate { get; set; } = true;
    public bool AutoReconnect { get; set; } = true;
    public bool LaunchWithWindows { get; set; } = false;
    public ConnectionMode Mode { get; set; } = ConnectionMode.AutoP2pThenRelay;
}

public sealed record LanWorld(string Motd, int Port, string SenderIp, DateTime DiscoveredAt)
{
    public override string ToString() => $"{Motd} (порт {Port})";
}

public sealed class ParticipantInfo
{
    public string Name { get; set; } = string.Empty;
    public string Role { get; set; } = "Игрок";
    public bool Online { get; set; }
    public string StatusText => Role == "Хост" ? "Хост" : (Online ? "Online" : "Offline");
}

public sealed class RoomInfo
{
    public string RoomId { get; set; } = string.Empty;
    public string RoomName { get; set; } = "Моя комната";
    public string InviteCode { get; set; } = string.Empty;
    public string PublicHost { get; set; } = string.Empty;
    public int PublicPort { get; set; }
    public int MaxPlayers { get; set; } = 8;
    public string ConnectionMode { get; set; } = "Relay";
    public List<ParticipantInfo> Participants { get; set; } = new();
}

public sealed record LogEntry(DateTime Timestamp, string Level, string Message)
{
    public string Formatted => $"[{Timestamp:HH:mm:ss}] [{Level}] {Message}";
}

public sealed record TunnelStartResult(
    bool Success,
    string PublicAddress,
    string ActiveMode,
    RoomInfo? Room,
    string? ErrorMessage);
