using System.Collections.Concurrent;
using System.Security.Cryptography;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var config = app.Configuration.GetSection("PortHole");
var publicHost = config["PublicHost"] ?? "127.0.0.1";
var apiToken = config["ApiToken"] ?? string.Empty;
var rangeStart = int.TryParse(config["PortRangeStart"], out var rs) ? rs : 25565;
var rangeEnd = int.TryParse(config["PortRangeEnd"], out var re) ? re : 25665;

var store = new RoomStore(publicHost, rangeStart, rangeEnd);

// Background cleanup of stale rooms (no heartbeat for 2 minutes)
_ = Task.Run(async () =>
{
    while (true)
    {
        await Task.Delay(TimeSpan.FromSeconds(30));
        store.CleanupStale(TimeSpan.FromMinutes(2));
    }
});

// Bearer token middleware (skips /api/health)
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api/health"))
    {
        await next();
        return;
    }

    if (!string.IsNullOrWhiteSpace(apiToken))
    {
        var auth = ctx.Request.Headers.Authorization.ToString();
        if (!auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            !CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(auth[7..].Trim()),
                System.Text.Encoding.UTF8.GetBytes(apiToken)))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await ctx.Response.WriteAsJsonAsync(new { error = "Invalid access token" });
            return;
        }
    }

    await next();
});

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    publicHost,
    activeRooms = store.ActiveCount,
    portRange = $"{rangeStart}-{rangeEnd}"
}));

app.MapPost("/api/rooms", (CreateRoomRequest req) =>
{
    var room = store.CreateRoom(req);
    return room is null
        ? Results.Problem("No public ports available in configured range.", statusCode: 503)
        : Results.Ok(room);
});

app.MapGet("/api/rooms/{roomId}", (string roomId) =>
{
    var room = store.GetRoom(roomId);
    return room is null ? Results.NotFound() : Results.Ok(room);
});

app.MapPost("/api/rooms/{roomId}/heartbeat", (string roomId, HeartbeatRequest req) =>
{
    var room = store.Heartbeat(roomId, req);
    return room is null ? Results.NotFound() : Results.Ok(room);
});

app.MapPost("/api/rooms/{roomId}/revoke-invite", (string roomId) =>
{
    var room = store.RevokeInvite(roomId);
    return room is null ? Results.NotFound() : Results.Ok(room);
});

app.MapPost("/api/rooms/join", (JoinRoomRequest req) =>
{
    var room = store.JoinByInvite(req.InviteCode, req.PlayerName);
    return room is null
        ? Results.NotFound(new { error = "Invite code invalid, revoked, or room is full." })
        : Results.Ok(room);
});

app.MapDelete("/api/rooms/{roomId}", (string roomId) =>
{
    return store.CloseRoom(roomId) ? Results.Ok(new { closed = true }) : Results.NotFound();
});

app.Run();

record CreateRoomRequest(string RoomName, string HostName, int MaxPlayers, string ConnectionMode);
record HeartbeatRequest(int ConnectedPlayers, string ConnectionMode);
record JoinRoomRequest(string InviteCode, string PlayerName);

record ParticipantDto(string Name, string Role, bool Online);

record RoomDto(
    string RoomId,
    string RoomName,
    string InviteCode,
    string PublicHost,
    int PublicPort,
    int MaxPlayers,
    string ConnectionMode,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastHeartbeat,
    List<ParticipantDto> Participants);

sealed class RoomStore
{
    private readonly string _publicHost;
    private readonly int _rangeStart;
    private readonly int _rangeEnd;
    private readonly object _portLock = new();
    private readonly HashSet<int> _usedPorts = new();
    private readonly ConcurrentDictionary<string, RoomDto> _rooms = new();

    public RoomStore(string publicHost, int rangeStart, int rangeEnd)
    {
        _publicHost = publicHost;
        _rangeStart = rangeStart;
        _rangeEnd = rangeEnd;
    }

    public int ActiveCount => _rooms.Count;

    public RoomDto? CreateRoom(CreateRoomRequest req)
    {
        int port;
        lock (_portLock)
        {
            port = Enumerable.Range(_rangeStart, _rangeEnd - _rangeStart + 1)
                .FirstOrDefault(p => !_usedPorts.Contains(p));
            if (port == 0) return null;
            _usedPorts.Add(port);
        }

        var roomId = Guid.NewGuid().ToString("N")[..12];
        var invite = GenerateInviteCode();
        var now = DateTimeOffset.UtcNow;
        var hostName = string.IsNullOrWhiteSpace(req.HostName) ? "Хозяин" : req.HostName.Trim();
        var roomName = string.IsNullOrWhiteSpace(req.RoomName) ? "Моя комната" : req.RoomName.Trim();
        var maxPlayers = Math.Clamp(req.MaxPlayers <= 0 ? 8 : req.MaxPlayers, 2, 50);

        var room = new RoomDto(
            roomId,
            roomName,
            invite,
            _publicHost,
            port,
            maxPlayers,
            string.IsNullOrWhiteSpace(req.ConnectionMode) ? "Relay" : req.ConnectionMode,
            now,
            now,
            new List<ParticipantDto> { new(hostName, "Хост", true) });

        _rooms[roomId] = room;
        return room;
    }

    public RoomDto? GetRoom(string roomId) =>
        _rooms.TryGetValue(roomId, out var r) ? r : null;

    public RoomDto? Heartbeat(string roomId, HeartbeatRequest req)
    {
        if (!_rooms.TryGetValue(roomId, out var r)) return null;
        var updated = r with
        {
            LastHeartbeat = DateTimeOffset.UtcNow,
            ConnectionMode = string.IsNullOrWhiteSpace(req.ConnectionMode) ? r.ConnectionMode : req.ConnectionMode
        };
        _rooms[roomId] = updated;
        return updated;
    }

    public RoomDto? RevokeInvite(string roomId)
    {
        if (!_rooms.TryGetValue(roomId, out var r)) return null;
        var updated = r with { InviteCode = GenerateInviteCode() };
        _rooms[roomId] = updated;
        return updated;
    }

    public RoomDto? JoinByInvite(string inviteCode, string playerName)
    {
        if (string.IsNullOrWhiteSpace(inviteCode)) return null;
        var entry = _rooms.Values.FirstOrDefault(
            r => string.Equals(r.InviteCode, inviteCode.Trim(), StringComparison.OrdinalIgnoreCase));
        if (entry is null) return null;
        if (entry.Participants.Count >= entry.MaxPlayers) return null;

        var name = string.IsNullOrWhiteSpace(playerName) ? $"Друг {entry.Participants.Count}" : playerName.Trim();
        var participants = entry.Participants.ToList();
        var existingIdx = participants.FindIndex(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0)
            participants[existingIdx] = participants[existingIdx] with { Online = true };
        else
            participants.Add(new ParticipantDto(name, "Игрок", true));

        var updated = entry with { Participants = participants, LastHeartbeat = DateTimeOffset.UtcNow };
        _rooms[entry.RoomId] = updated;
        return updated;
    }

    public bool CloseRoom(string roomId)
    {
        if (!_rooms.TryRemove(roomId, out var removed)) return false;
        lock (_portLock)
        {
            _usedPorts.Remove(removed.PublicPort);
        }
        return true;
    }

    public void CleanupStale(TimeSpan maxAge)
    {
        var cutoff = DateTimeOffset.UtcNow - maxAge;
        foreach (var kv in _rooms)
        {
            if (kv.Value.LastHeartbeat < cutoff)
                CloseRoom(kv.Key);
        }
    }

    private static string GenerateInviteCode()
    {
        var num = RandomNumberGenerator.GetInt32(10000, 99999);
        return $"MC-{num}";
    }
}
