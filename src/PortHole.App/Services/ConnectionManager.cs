using PortHole.App.Models;

namespace PortHole.App.Services;

/// <summary>
/// Orchestrates tunnel creation: validates local Minecraft LAN port, attempts P2P first,
/// and automatically falls back to encrypted FRP Relay when direct connection is unavailable.
/// </summary>
public sealed class ConnectionManager : IDisposable
{
    private readonly LogService _log;
    private readonly P2pProbeService _p2p;
    private readonly FrpRelayService _relay;
    private readonly RoomApiClient _roomApi;

    private AppSettings? _activeSettings;
    private RoomInfo? _activeRoom;

    public event Action<string>? TunnelDropped;

    public ConnectionManager(LogService log)
    {
        _log = log;
        _p2p = new P2pProbeService();
        _relay = new FrpRelayService(log);
        _roomApi = new RoomApiClient();

        _relay.UnexpectedExit += reason => TunnelDropped?.Invoke(reason);
    }

    public async Task<TunnelStartResult> StartTunnelAsync(
        AppSettings settings,
        int localPort,
        Action<TunnelState, string> progress,
        CancellationToken ct = default)
    {
        _activeSettings = settings;

        // Step 1: Verify local Minecraft LAN port
        progress(TunnelState.CheckingPort, "Проверка локального порта Minecraft...");
        var (isLocalOpen, _) = await LocalPortChecker.CheckTcpPortAsync("127.0.0.1", localPort, 1500, ct);
        if (!isLocalOpen)
        {
            return new TunnelStartResult(
                false,
                string.Empty,
                string.Empty,
                null,
                $"Локальный порт {localPort} недоступен. Открой мир для сети в Minecraft.");
        }

        _log.Info($"Локальный Minecraft обнаружен на 127.0.0.1:{localPort}.");

        // Step 2: Try P2P first if allowed
        if (settings.Mode == ConnectionMode.AutoP2pThenRelay)
        {
            progress(TunnelState.ConnectingP2p, "Попытка прямого P2P-соединения...");
            var (stunOk, publicIp, _) = await _p2p.TryDiscoverPublicEndpointAsync(ct);
            if (stunOk && !string.IsNullOrEmpty(publicIp))
            {
                _log.Info($"STUN определил внешний IP: {publicIp}");
                var directOk = await _p2p.CheckDirectTcpReachabilityAsync(publicIp, localPort, ct);
                if (directOk)
                {
                    var p2pAddress = $"{publicIp}:{localPort}";
                    RoomInfo? p2pRoom = null;
                    try
                    {
                        p2pRoom = await _roomApi.CreateRoomAsync(settings, "P2P", ct);
                    }
                    catch (Exception ex)
                    {
                        _log.Warn($"Комната в API не создана (P2P работает напрямую): {ex.Message}");
                    }

                    _activeRoom = p2pRoom;
                    _log.Info($"Туннель P2P запущен: {p2pAddress}");
                    return new TunnelStartResult(true, p2pAddress, "P2P", p2pRoom, null);
                }

                _log.Info("Прямое P2P-подключение закрыто NAT/роутером — переключаюсь на Relay.");
            }
            else
            {
                _log.Info("STUN недоступен — переключаюсь на Relay.");
            }
        }

        // Step 3: Automatic Relay fallback via Room API + FRP
        progress(TunnelState.ConnectingRelay, "Подключение через Relay (FRP + TLS)...");

        if (string.IsNullOrWhiteSpace(settings.ApiBaseUrl) || string.IsNullOrWhiteSpace(settings.ServerHost))
        {
            return new TunnelStartResult(
                false,
                string.Empty,
                string.Empty,
                null,
                "Для Relay укажи Server Host (VPS) и URL API комнат в настройках.");
        }

        RoomInfo? room;
        try
        {
            room = await _roomApi.CreateRoomAsync(settings, "Relay", ct);
        }
        catch (Exception ex)
        {
            _log.Error($"Ошибка регистрации комнаты на API: {ex.Message}");
            return new TunnelStartResult(false, string.Empty, string.Empty, null, $"Ошибка API сервера: {ex.Message}");
        }

        if (room is null || room.PublicPort <= 0)
        {
            return new TunnelStartResult(false, string.Empty, string.Empty, null, "Сервер не выделил публичный порт.");
        }

        var (started, relayError) = await _relay.StartAsync(
            settings,
            localPort,
            room.PublicPort,
            $"mc-{room.RoomId}",
            ct);

        if (!started)
        {
            await _roomApi.CloseRoomAsync(settings, room.RoomId, CancellationToken.None);
            return new TunnelStartResult(false, string.Empty, string.Empty, null, relayError ?? "Не удалось запустить FRP Relay.");
        }

        _activeRoom = room;
        var host = string.IsNullOrWhiteSpace(room.PublicHost) ? settings.ServerHost : room.PublicHost;
        var publicAddress = $"{host}:{room.PublicPort}";
        _log.Info($"Туннель Relay запущен: {publicAddress}");

        return new TunnelStartResult(true, publicAddress, "Relay", room, null);
    }

    public async Task<RoomInfo?> RefreshRoomAsync(int connectedPlayers, string activeMode, CancellationToken ct = default)
    {
        if (_activeSettings is null || _activeRoom is null) return null;
        return await _roomApi.HeartbeatAsync(_activeSettings, _activeRoom.RoomId, connectedPlayers, activeMode, ct);
    }

    public async Task<RoomInfo?> RevokeInviteAsync(CancellationToken ct = default)
    {
        if (_activeSettings is null || _activeRoom is null) return null;
        var updated = await _roomApi.RevokeInviteAsync(_activeSettings, _activeRoom.RoomId, ct);
        if (updated is not null) _activeRoom = updated;
        return updated;
    }

    public async Task StopTunnelAsync()
    {
        _relay.Stop();

        if (_activeSettings is not null && _activeRoom is not null)
        {
            await _roomApi.CloseRoomAsync(_activeSettings, _activeRoom.RoomId);
            _activeRoom = null;
        }

        _log.Info("Туннель и комната закрыты.");
    }

    public void Dispose()
    {
        _relay.Dispose();
    }
}
