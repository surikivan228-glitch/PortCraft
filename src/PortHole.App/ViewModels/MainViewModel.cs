using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PortHole.App.Models;
using PortHole.App.Services;

namespace PortHole.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly SettingsStore _settingsStore = new();
    private readonly MinecraftLanDiscovery _lanDiscovery = new();
    private readonly LogService _log = new();
    private readonly ConnectionManager _connectionManager;
    private readonly DispatcherTimer _monitorTimer;

    private AppSettings _settings;
    private TunnelState _state = TunnelState.Idle;
    private CancellationTokenSource? _tunnelCts;

    private string _portInput = "54321";
    private string _publicAddress = "—";
    private string _statusBadge = "Offline";
    private string _statusMessage = "Готов к запуску";
    private string _connectionType = "P2P / Relay";
    private string _pingText = "—";
    private string _copyButtonText = "Копировать";
    private string _inviteCode = "—";
    private string _activeTab = "Main"; // Main, Room, Settings, Logs
    private bool _isRunning;
    private bool _isBusy;
    private int _connectedPlayers;

    public ObservableCollection<ParticipantInfo> Participants { get; } = new();
    public ObservableCollection<LogEntry> Logs => _log.Entries;

    public event PropertyChangedEventHandler? PropertyChanged;

    public MainViewModel()
    {
        _settings = _settingsStore.Load();
        _connectionManager = new ConnectionManager(_log);
        _connectionManager.TunnelDropped += OnTunnelDropped;

        ToggleTunnelCommand = new RelayCommand(async _ => await ToggleTunnelAsync(), _ => !IsBusy);
        DiscoverPortCommand = new RelayCommand(async _ => await DiscoverPortAsync(), _ => !IsRunning && !IsBusy);
        CopyAddressCommand = new RelayCommand(_ => CopyAddress(), _ => IsRunning && PublicAddress != "—");
        CopyInviteCommand = new RelayCommand(_ => CopyInvite(), _ => InviteCode != "—");
        RevokeInviteCommand = new RelayCommand(async _ => await RevokeInviteAsync(), _ => IsRunning);
        SaveSettingsCommand = new RelayCommand(_ => SaveSettings());
        ClearLogsCommand = new RelayCommand(_ => _log.Clear());
        SwitchTabCommand = new RelayCommand(p => ActiveTab = p?.ToString() ?? "Main");

        _monitorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _monitorTimer.Tick += async (_, _) => await MonitorTickAsync();

        _log.Info("PortHole запущен.");
    }

    public ICommand ToggleTunnelCommand { get; }
    public ICommand DiscoverPortCommand { get; }
    public ICommand CopyAddressCommand { get; }
    public ICommand CopyInviteCommand { get; }
    public ICommand RevokeInviteCommand { get; }
    public ICommand SaveSettingsCommand { get; }
    public ICommand ClearLogsCommand { get; }
    public ICommand SwitchTabCommand { get; }

    public string PortInput
    {
        get => _portInput;
        set { _portInput = value; OnPropertyChanged(); }
    }

    public string PublicAddress
    {
        get => _publicAddress;
        set { _publicAddress = value; OnPropertyChanged(); }
    }

    public string StatusBadge
    {
        get => _statusBadge;
        set { _statusBadge = value; OnPropertyChanged(); }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); }
    }

    public string ConnectionType
    {
        get => _connectionType;
        set { _connectionType = value; OnPropertyChanged(); }
    }

    public string PingText
    {
        get => _pingText;
        set { _pingText = value; OnPropertyChanged(); }
    }

    public string CopyButtonText
    {
        get => _copyButtonText;
        set { _copyButtonText = value; OnPropertyChanged(); }
    }

    public string InviteCode
    {
        get => _inviteCode;
        set { _inviteCode = value; OnPropertyChanged(); }
    }

    public string ActiveTab
    {
        get => _activeTab;
        set { _activeTab = value; OnPropertyChanged(); }
    }

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            _isRunning = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PrimaryButtonText));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            _isBusy = value;
            OnPropertyChanged();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public int ConnectedPlayers
    {
        get => _connectedPlayers;
        set { _connectedPlayers = value; OnPropertyChanged(); }
    }

    public string PrimaryButtonText => IsRunning ? "ОСТАНОВИТЬ ТУННЕЛЬ" : "ЗАПУСТИТЬ ТУННЕЛЬ";

    // Settings bindings
    public string ServerHost
    {
        get => _settings.ServerHost;
        set { _settings.ServerHost = value; OnPropertyChanged(); }
    }

    public string FrpServerPort
    {
        get => _settings.FrpServerPort.ToString();
        set
        {
            if (int.TryParse(value, out var p) && p is >= 1 and <= 65535)
                _settings.FrpServerPort = p;
            OnPropertyChanged();
        }
    }

    public string ApiBaseUrl
    {
        get => _settings.ApiBaseUrl;
        set { _settings.ApiBaseUrl = value; OnPropertyChanged(); }
    }

    public string AccessToken
    {
        get => _settings.AccessToken;
        set { _settings.AccessToken = value; OnPropertyChanged(); }
    }

    public string FrpcExecutablePath
    {
        get => _settings.FrpcExecutablePath;
        set { _settings.FrpcExecutablePath = value; OnPropertyChanged(); }
    }

    public string HostName
    {
        get => _settings.HostName;
        set { _settings.HostName = value; OnPropertyChanged(); }
    }

    public string RoomName
    {
        get => _settings.RoomName;
        set { _settings.RoomName = value; OnPropertyChanged(); }
    }

    public string MaxPlayers
    {
        get => _settings.MaxPlayers.ToString();
        set
        {
            if (int.TryParse(value, out var n) && n is >= 2 and <= 50)
                _settings.MaxPlayers = n;
            OnPropertyChanged();
        }
    }

    public bool AutoReconnect
    {
        get => _settings.AutoReconnect;
        set { _settings.AutoReconnect = value; OnPropertyChanged(); }
    }

    public bool LaunchWithWindows
    {
        get => _settings.LaunchWithWindows;
        set
        {
            _settings.LaunchWithWindows = value;
            StartupManager.SetEnabled(value);
            OnPropertyChanged();
        }
    }

    public bool RelayOnly
    {
        get => _settings.Mode == ConnectionMode.RelayOnly;
        set
        {
            _settings.Mode = value ? ConnectionMode.RelayOnly : ConnectionMode.AutoP2pThenRelay;
            OnPropertyChanged();
        }
    }

    private async Task DiscoverPortAsync()
    {
        IsBusy = true;
        StatusMessage = "Поиск мира Minecraft LAN (до 8 сек)...";
        _log.Info("Поиск Minecraft LAN broadcast на 224.0.2.60:4445...");

        try
        {
            var world = await _lanDiscovery.DiscoverAsync(TimeSpan.FromSeconds(8));
            if (world is not null)
            {
                PortInput = world.Port.ToString();
                StatusMessage = $"Найден мир: {world.Motd} (порт {world.Port})";
                _log.Info($"Обнаружен Minecraft LAN: {world}");
            }
            else
            {
                StatusMessage = "Мир не найден. Проверь, что нажато «Открыть для сети».";
                _log.Warn("Автопоиск не обнаружил активный LAN-мир.");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ToggleTunnelAsync()
    {
        if (IsRunning)
        {
            await StopTunnelAsync();
            return;
        }

        if (!LocalPortChecker.IsValidPort(PortInput, out var port))
        {
            StatusBadge = "Error";
            StatusMessage = "Введи корректный порт от 1024 до 65535.";
            return;
        }

        IsBusy = true;
        _tunnelCts = new CancellationTokenSource();

        try
        {
            var result = await _connectionManager.StartTunnelAsync(
                _settings,
                port,
                (state, msg) =>
                {
                    _state = state;
                    Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        StatusBadge = state == TunnelState.Online ? "Online" : "Connecting";
                        StatusMessage = msg;
                    });
                },
                _tunnelCts.Token);

            if (result.Success)
            {
                IsRunning = true;
                _state = TunnelState.Online;
                PublicAddress = result.PublicAddress;
                ConnectionType = result.ActiveMode;
                StatusBadge = "Online";
                StatusMessage = "Туннель активен. Отправь адрес другу.";

                Participants.Clear();
                if (result.Room is not null)
                {
                    InviteCode = result.Room.InviteCode;
                    foreach (var p in result.Room.Participants)
                        Participants.Add(p);
                }
                else
                {
                    InviteCode = "—";
                    Participants.Add(new ParticipantInfo { Name = _settings.HostName, Role = "Хост", Online = true });
                }

                ConnectedPlayers = Math.Max(0, Participants.Count(p => p.Online && p.Role != "Хост"));
                _monitorTimer.Start();
            }
            else
            {
                StatusBadge = "Error";
                StatusMessage = result.ErrorMessage ?? "Ошибка запуска туннеля.";
                _log.Error(StatusMessage);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task StopTunnelAsync()
    {
        IsBusy = true;
        _monitorTimer.Stop();
        _tunnelCts?.Cancel();

        try
        {
            await _connectionManager.StopTunnelAsync();
        }
        finally
        {
            IsRunning = false;
            _state = TunnelState.Idle;
            PublicAddress = "—";
            InviteCode = "—";
            PingText = "—";
            ConnectionType = "P2P / Relay";
            StatusBadge = "Offline";
            StatusMessage = "Туннель остановлен.";
            ConnectedPlayers = 0;
            Participants.Clear();
            IsBusy = false;
        }
    }

    private async Task MonitorTickAsync()
    {
        if (!IsRunning) return;

        if (LocalPortChecker.IsValidPort(PortInput, out var localPort))
        {
            var (_, latency) = await LocalPortChecker.CheckTcpPortAsync("127.0.0.1", localPort, 1000);
            PingText = latency >= 0 ? $"{latency} ms" : "—";
        }

        var updatedRoom = await _connectionManager.RefreshRoomAsync(ConnectedPlayers, ConnectionType);
        if (updatedRoom is not null)
        {
            Participants.Clear();
            foreach (var p in updatedRoom.Participants)
                Participants.Add(p);
            ConnectedPlayers = Math.Max(0, Participants.Count(p => p.Online && p.Role != "Хост"));
        }
    }

    private void OnTunnelDropped(string reason)
    {
        Application.Current?.Dispatcher.BeginInvoke(async () =>
        {
            _log.Warn($"Разрыв соединения: {reason}");
            if (_settings.AutoReconnect && IsRunning)
            {
                StatusBadge = "Reconnecting";
                StatusMessage = "Переподключение...";
                await StopTunnelAsync();
                await ToggleTunnelAsync();
            }
            else
            {
                await StopTunnelAsync();
                StatusMessage = reason;
            }
        });
    }

    private void CopyAddress()
    {
        if (string.IsNullOrWhiteSpace(PublicAddress) || PublicAddress == "—") return;
        Clipboard.SetText(PublicAddress);
        CopyButtonText = "Скопировано";
        var resetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) };
        resetTimer.Tick += (_, _) =>
        {
            CopyButtonText = "Копировать";
            resetTimer.Stop();
        };
        resetTimer.Start();
    }

    private void CopyInvite()
    {
        if (string.IsNullOrWhiteSpace(InviteCode) || InviteCode == "—") return;
        Clipboard.SetText(InviteCode);
        StatusMessage = $"Код приглашения {InviteCode} скопирован.";
    }

    private async Task RevokeInviteAsync()
    {
        var updated = await _connectionManager.RevokeInviteAsync();
        if (updated is not null)
        {
            InviteCode = updated.InviteCode;
            StatusMessage = $"Приглашение обновлено: {InviteCode}";
            _log.Info($"Старое приглашение отозвано. Новый код: {InviteCode}");
        }
    }

    private void SaveSettings()
    {
        _settingsStore.Save(_settings);
        StatusMessage = "Настройки сохранены (зашифрованы DPAPI).";
        _log.Info("Настройки сохранены в зашифрованном виде.");
    }

    public void Dispose()
    {
        _monitorTimer.Stop();
        _tunnelCts?.Cancel();
        _connectionManager.Dispose();
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
