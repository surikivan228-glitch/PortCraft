# PortHole 1.0

Самостоятельная Windows-программа (C# / .NET 8 / WPF) для совместной игры в **Minecraft Java Edition** через интернет без создания выделенного сервера.

## Как работает
1. Запусти Minecraft → зайди в одиночный мир → **«Открыть для сети»**.
2. В PortHole введи порт вручную или нажми **«Найти порт»** (автообнаружение Minecraft LAN через UDP multicast `224.0.2.60:4445`).
3. Нажми **«ЗАПУСТИТЬ ТУННЕЛЬ»**:
   - Проверяется валидность порта и доступность локального Minecraft на `127.0.0.1:<port>`.
   - Сначала выполняется попытка прямого соединения (**P2P** / STUN + проверка доступности).
   - Если прямое соединение невозможно (NAT / провайдер), клиент автоматически переключается на **Relay** через **FRP (`frpc.exe`)** с включённым **TLS** и проверкой сертификата.
   - В API координации регистрируется комната с уникальным кодом приглашения (например, `MC-48291`), ограничением участников и выделенным публичным портом из безопасного диапазона.
4. Отправь другу внешний адрес `IP:PORT` — он вставляет его в **Minecraft → Сетевая игра → Прямое подключение** без установки модов.

## Структура проекта
- `src/PortHole.App/` — Windows WPF-клиент (.NET 8, x64):
  - Автопоиск Minecraft LAN (`MinecraftLanDiscovery.cs`)
  - Проверка локального TCP-порта и SLP ping (`LocalPortChecker.cs`)
  - STUN/P2P-диагностика (`P2pProbeService.cs`)
  - Управление FRP-туннелем с TLS (`FrpRelayService.cs`)
  - Оркестрация P2P → Relay и автопереподключение (`ConnectionManager.cs`)
  - Клиент API комнат и приглашений (`RoomApiClient.cs`)
  - Шифрованное хранение настроек через Windows DPAPI (`SettingsStore.cs`)
  - Автозапуск с Windows через реестр (`StartupManager.cs`)
  - Журнал событий и ошибок (`LogService.cs`)
- `server/PortHole.Server/` — ASP.NET Core .NET 8 Minimal API (координация, комнаты, приглашения, отзыв кодов, пул публичных портов, авторизация по токену).
- `server/frps.toml` и `server/docker-compose.yml` — готовая конфигурация Relay-сервера FRP для VPS.
- `build.ps1` — сборка single-file `.exe` (`win-x64`).
- `installer/PortHole.iss` — сценарий Inno Setup для сборки установщика Windows.

## Сборка клиента (Windows 10/11 x64)
Требования: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
.\build.ps1
```
Готовый файл появится в `dist\PortHole.exe`.
Для режима Relay положи официальный `frpc.exe` ([fatedier/frp](https://github.com/fatedier/frp/releases)) рядом с `PortHole.exe` (или укажи путь в настройках).

Для сборки установщика (при установленном Inno Setup 6):
```powershell
iscc .\installer\PortHole.iss
```

## Развёртывание VPS-сервера (Relay + Rooms API)
```bash
cd server
# Отредактируй токен и домен в frps.toml и docker-compose.yml
# Положи TLS-сертификат server.crt / server.key в server/certs/
docker compose up -d --build
```

## Безопасность
- Проброс разрешён **только** на `127.0.0.1:<порт_Minecraft>` (никаких произвольных портов или других локальных сервисов).
- FRP-туннель использует TLS (`transport.tls.enable = true`) и проверку сертификата сервера.
- Настройки и токен доступа хранятся локально в зашифрованном виде через Windows DPAPI (`%AppData%\PortHole\settings.dat`).
- API защищён Bearer-токеном; на VPS ограничен диапазон публичных портов (`allowPorts = 25565-25665`).
- Поддерживается мгновенный отзыв кода приглашения и автоматическое закрытие комнаты при остановке туннеля или выходе из программы.
