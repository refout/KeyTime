# Copies KeyMouseStats.exe to a stable per-user location and enables logon autostart.
# Keeping the exe in a fixed folder matters: the HKCU Run entry points at that exact path.
param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\dist\KeyMouseStats.exe'),
    [switch]$NoLaunch
)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $Exe).Path
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\KeyMouseStats'
$target = Join-Path $installDir 'KeyMouseStats.exe'

New-Item -ItemType Directory -Force -Path $installDir | Out-Null

# Stop an existing installed daemon first so the exe file is not locked during copy.
if (Test-Path -LiteralPath $target) {
    & $target --stop 2>$null | Out-Null
    Start-Sleep -Milliseconds 300
}

if (-not $source.Equals($target, [StringComparison]::OrdinalIgnoreCase)) {
    Copy-Item -LiteralPath $source -Destination $target -Force
}

# Stop any daemon still running from another path on this data directory.
& $target --stop 2>$null | Out-Null
Start-Sleep -Milliseconds 300

& $target --install-autostart
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ''
Write-Host "安装位置：$target"
Write-Host '开机自启已注册到当前用户的 Run 键（无需管理员权限）。'
Write-Host '双击安装后的 KeyMouseStats.exe 即可打开 TUI；数据保存在 %LOCALAPPDATA%\KeyMouseStats。'

if (-not $NoLaunch) {
    Start-Process -FilePath $target
}