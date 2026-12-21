# Publishes the NativeAOT build on a machine that has the Visual Studio C++ toolchain.
# GitHub Actions runs the same `dotnet publish` command on windows-latest; see .github/workflows/build-aot.yml.
param(
    [string]$Runtime = 'win-x64',
    [string]$Output = (Join-Path $PSScriptRoot '..\publish\aot')
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$hasVcTools = $false
if (Test-Path -LiteralPath $vswhere) {
    $installPath = & $vswhere -latest -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath 2>$null
    if ($installPath) { $hasVcTools = $true }
}

if (-not $hasVcTools) {
    Write-Host '未找到 NativeAOT 所需的 Visual Studio C++ 生成工具（MSVC 链接器）。' -ForegroundColor Yellow
    Write-Host '处理方式一：安装 Visual Studio Build Tools 的“使用 C++ 的桌面开发”工作负载与 Windows SDK 后重新运行本脚本。'
    Write-Host '处理方式二（推荐）：把仓库推到 GitHub，.github/workflows/build-aot.yml 会在 windows-latest 上自动发布 AOT exe 并上传为 artifact。'
    Write-Host '本脚本不会自动安装任何系统组件。'
    exit 2
}

Push-Location $projectRoot
try {
    dotnet publish 'src\KeyMouseStats\KeyMouseStats.csproj' `
        -c Release -r $Runtime --self-contained true `
        -p:PublishAot=true -p:DebugType=None -p:DebugSymbols=false `
        -o $Output
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}