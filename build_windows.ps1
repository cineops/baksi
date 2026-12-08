# CINEOPS · BAKSI v1.2.0 — Yerel Windows Derleme Betiği (PowerShell)
# Gereksinim: .NET 8 SDK (https://dotnet.microsoft.com/download/dotnet/8.0)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "  CINEOPS · BAKSI v1.2.0 Derleniyor (Windows x64)..." -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan

# 1. Çerçeveye Bağımlı (Framework-Dependent, küçük boyutlu ~2 MB, .NET 8 Desktop Runtime kullanır)
dotnet publish "src\CineOPS.Baksi\CineOPS.Baksi.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -o "publish\BAKSI-win-x64"

# 2. Tek Parça Taşınabilir (Self-Contained, .NET kurulu olmayan kabin bilgisayarları için)
dotnet publish "src\CineOPS.Baksi\CineOPS.Baksi.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o "publish\BAKSI-win-x64-standalone"

Write-Host ""
Write-Host "[OK] Derleme başarıyla tamamlandı!" -ForegroundColor Green
Write-Host "  -> Standart sürüm : publish\BAKSI-win-x64\BAKSI.exe"
Write-Host "  -> Taşınabilir    : publish\BAKSI-win-x64-standalone\BAKSI.exe"
Write-Host "  -> MSIX paketi    : .\packaging\msix\build_msix.ps1 ile üretebilirsiniz."
