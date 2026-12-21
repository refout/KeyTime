# Local fallback build (CoreCLR single-file, not NativeAOT) for machines without the MSVC linker.
# For the real NativeAOT executable use publish-aot.ps1 or the GitHub Actions workflow.
param(
    [string]$Runtime = 'win-x64',
    [string]$Output = (Join-Path $PSScriptRoot '..\dist')
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Push-Location $projectRoot
try {
    dotnet publish 'src\KeyMouseStats\KeyMouseStats.csproj' `
        -c Release -r $Runtime --self-contained true `
        -p:PublishAot=false -p:PublishSingleFile=true -p:PublishTrimmed=false `
        -p:DebugType=None -p:DebugSymbols=false `
        -o $Output
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}