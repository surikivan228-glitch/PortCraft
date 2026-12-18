$ErrorActionPreference = "Stop"

Write-Host "Publishing PortHole.App (win-x64, single-file)..." -ForegroundColor Green
dotnet publish ".\src\PortHole.App\PortHole.App.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -o ".\dist"

Write-Host "Done! Output: .\dist\PortHole.exe" -ForegroundColor Green
Write-Host "Place frpc.exe next to PortHole.exe to enable FRP Relay fallback." -ForegroundColor Yellow
