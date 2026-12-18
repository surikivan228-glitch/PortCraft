using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using PortHole.App.Models;

namespace PortHole.App.Services;

public sealed class RoomApiClient
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    private void ApplyHeaders(AppSettings settings)
    {
        _http.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(settings.AccessToken)
            ? null
            : new AuthenticationHeaderValue("Bearer", settings.AccessToken);
    }

    public async Task<RoomInfo?> CreateRoomAsync(AppSettings settings, string mode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(settings.ApiBaseUrl))
            return null;

        ApplyHeaders(settings);
        var url = $"{settings.ApiBaseUrl.TrimEnd('/')}/api/rooms";
        var payload = new
        {
            roomName = settings.RoomName,
            hostName = settings.HostName,
            maxPlayers = settings.MaxPlayers,
            connectionMode = mode
        };

        var resp = await _http.PostAsJsonAsync(url, payload, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<RoomInfo>(_jsonOpts, ct);
    }

    public async Task<RoomInfo?> HeartbeatAsync(
        AppSettings settings,
        string roomId,
        int connectedPlayers,
        string mode,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(settings.ApiBaseUrl) || string.IsNullOrWhiteSpace(roomId))
            return null;

        ApplyHeaders(settings);
        var url = $"{settings.ApiBaseUrl.TrimEnd('/')}/api/rooms/{roomId}/heartbeat";
        var resp = await _http.PostAsJsonAsync(url, new { connectedPlayers, connectionMode = mode }, ct);
        if (!resp.IsSuccessStatusCode) return null;
        return await resp.Content.ReadFromJsonAsync<RoomInfo>(_jsonOpts, ct);
    }

    public async Task<RoomInfo?> RevokeInviteAsync(AppSettings settings, string roomId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(settings.ApiBaseUrl) || string.IsNullOrWhiteSpace(roomId))
            return null;

        ApplyHeaders(settings);
        var url = $"{settings.ApiBaseUrl.TrimEnd('/')}/api/rooms/{roomId}/revoke-invite";
        var resp = await _http.PostAsync(url, null, ct);
        if (!resp.IsSuccessStatusCode) return null;
        return await resp.Content.ReadFromJsonAsync<RoomInfo>(_jsonOpts, ct);
    }

    public async Task CloseRoomAsync(AppSettings settings, string roomId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(settings.ApiBaseUrl) || string.IsNullOrWhiteSpace(roomId))
            return;

        try
        {
            ApplyHeaders(settings);
            var url = $"{settings.ApiBaseUrl.TrimEnd('/')}/api/rooms/{roomId}";
            await _http.DeleteAsync(url, ct);
        }
        catch
        {
            // Best-effort close
        }
    }
}
