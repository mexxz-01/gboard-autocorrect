# Gboard Autocorrect for Windows - 1-Line Installer
# irm https://raw.githubusercontent.com/mexxz-01/gboard-autocorrect/main/install.ps1 | iex
$ErrorActionPreference = 'Stop'
Write-Host ""
Write-Host "  Gboard Autocorrect for Windows - Installer" -ForegroundColor Cyan
Write-Host "  ==========================================" -ForegroundColor Cyan
Write-Host ""
$api = "https://api.github.com/repos/mexxz-01/gboard-autocorrect/releases/latest"
Write-Host "  Fetching latest release..." -ForegroundColor Gray
$rel   = Invoke-RestMethod -Uri $api -Headers @{'User-Agent'='GboardInstaller'}
$asset = $rel.assets | Where-Object { $_.name -eq 'GboardAutocorrectSetup.exe' } | Select-Object -First 1
if (-not $asset) { throw "GboardAutocorrectSetup.exe not found in latest release." }
$tmp  = Join-Path $env:TEMP 'GboardAutocorrectSetup.exe'
Write-Host "  Downloading $($asset.name) ($([math]::Round($asset.size/1KB)) KB)..." -ForegroundColor Gray
Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $tmp -UseBasicParsing
Write-Host "  Launching setup wizard..." -ForegroundColor Green
Start-Process -FilePath $tmp -Wait
Write-Host ""
Write-Host "  Done! Gboard Autocorrect is installed." -ForegroundColor Green
Write-Host "  Shortcut added to Desktop and Start Menu." -ForegroundColor Gray
