using System.Diagnostics;
using System.IO;
using System.Text;
using PortHole.App.Models;

namespace PortHole.App.Services;

/// <summary>
/// Manages the official FRP client (frpc.exe) subprocess for encrypted Relay tunneling.
/// Strictly binds only to 127.0.0.1:&lt;minecraft_port&gt;.
/// </summary>
public sealed class FrpRelayService : IDisposable
{
    private readonly LogService _log;
    private Process? _process;
    private string? _tempConfigPath;

    public event Action<string>? UnexpectedExit;

    public bool IsRunning => _process is not null && !_process.HasExited;

    public FrpRelayService(LogService log)
    {
        _log = log;
    }

    public async Task<(bool Started, string? Error)> StartAsync(
        AppSettings settings,
        int localMinecraftPort,
        int remotePublicPort,
        string proxyName,
        CancellationToken ct = default)
    {
        Stop();

        var frpcPath = ResolveFrpcPath(settings.FrpcExecutablePath);
        if (frpcPath is null)
        {
            return (false, "Не найден frpc.exe. Помести официальный frpc.exe рядом с PortHole.exe или укажи путь в настройках.");
        }

        if (string.IsNullOrWhiteSpace(settings.ServerHost))
        {
            return (false, "Не указан адрес Relay-сервера (VPS) в настройках.");
        }

        _tempConfigPath = Path.Combine(Path.GetTempPath(), $"porthole-{Guid.NewGuid():N}.toml");
        var toml = BuildTomlConfig(settings, localMinecraftPort, remotePublicPort, proxyName);
        await File.WriteAllTextAsync(_tempConfigPath, toml, Encoding.UTF8, ct);

        var startInfo = new ProcessStartInfo
        {
            FileName = frpcPath,
            Arguments = $"-c \"{_tempConfigPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        var startedTcs = new TaskCompletionSource<(bool, string?)>();

        _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        _process.OutputDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            _log.Info($"[FRP] {e.Data}");
            if (e.Data.Contains("start proxy success", StringComparison.OrdinalIgnoreCase))
                startedTcs.TrySetResult((true, null));
            else if (e.Data.Contains("login to server failed", StringComparison.OrdinalIgnoreCase) ||
                     e.Data.Contains("start error", StringComparison.OrdinalIgnoreCase))
                startedTcs.TrySetResult((false, e.Data));
        };
        _process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
                _log.Warn($"[FRP] {e.Data}");
        };
        _process.Exited += (_, _) =>
        {
            var reason = $"frpc завершился (код {_process?.ExitCode})";
            if (!startedTcs.Task.IsCompleted)
                startedTcs.TrySetResult((false, reason));
            else
                UnexpectedExit?.Invoke(reason);
        };

        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));

        try
        {
            return await startedTcs.Task.WaitAsync(cts.Token);
        }
        catch (TimeoutException)
        {
            Stop();
            return (false, "Таймаут подключения к FRP Relay-серверу.");
        }
    }

    public void Stop()
    {
        try
        {
            if (_process is not null)
            {
                if (!_process.HasExited)
                    _process.Kill(entireProcessTree: true);
                _process.Dispose();
                _process = null;
            }
        }
        catch { }

        if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
        {
            try { File.Delete(_tempConfigPath); } catch { }
            _tempConfigPath = null;
        }
    }

    private static string? ResolveFrpcPath(string configuredPath)
    {
        if (File.Exists(configuredPath))
            return Path.GetFullPath(configuredPath);

        var appDirCandidate = Path.Combine(AppContext.BaseDirectory, "frpc.exe");
        return File.Exists(appDirCandidate) ? appDirCandidate : null;
    }

    private static string BuildTomlConfig(
        AppSettings settings,
        int localMinecraftPort,
        int remotePublicPort,
        string proxyName)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"serverAddr = \"{EscapeToml(settings.ServerHost)}\"");
        sb.AppendLine($"serverPort = {settings.FrpServerPort}");
        sb.AppendLine("auth.method = \"token\"");
        sb.AppendLine($"auth.token = \"{EscapeToml(settings.AccessToken)}\"");
        sb.AppendLine("transport.tls.enable = true");
        sb.AppendLine($"transport.tls.disableCustomTLSFirstByte = true");
        sb.AppendLine($"transport.tls.serverName = \"{EscapeToml(settings.ServerHost)}\"");
        sb.AppendLine();
        sb.AppendLine("[[proxies]]");
        sb.AppendLine($"name = \"{EscapeToml(proxyName)}\"");
        sb.AppendLine("type = \"tcp\"");
        sb.AppendLine("localIP = \"127.0.0.1\"");
        sb.AppendLine($"localPort = {localMinecraftPort}");
        sb.AppendLine($"remotePort = {remotePublicPort}");
        return sb.ToString();
    }

    private static string EscapeToml(string value) =>
        value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    public void Dispose() => Stop();
}
