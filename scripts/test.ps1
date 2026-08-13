[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$DotnetPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$dotnet = $DotnetPath
if ([string]::IsNullOrWhiteSpace($dotnet)) { $dotnet = $env:DBC_WORKBENCH_DOTNET }
if ([string]::IsNullOrWhiteSpace($dotnet) -and (Test-Path 'D:\Application\dotnet\8.0\dotnet.exe')) {
    $dotnet = 'D:\Application\dotnet\8.0\dotnet.exe'
}
if ([string]::IsNullOrWhiteSpace($dotnet)) {
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -ne $command) { $dotnet = $command.Source }
}
if ([string]::IsNullOrWhiteSpace($dotnet) -or -not (Test-Path -LiteralPath $dotnet -PathType Leaf)) {
    throw 'A .NET 8 SDK was not found. Pass -DotnetPath or set DBC_WORKBENCH_DOTNET.'
}
$coreTests = Join-Path $repoRoot 'tests\DbcWorkbench.Core.Tests\DbcWorkbench.Core.Tests.csproj'
$appTests = Join-Path $repoRoot 'tests\DbcWorkbench.App.Tests\DbcWorkbench.App.Tests.csproj'

& (Join-Path $PSScriptRoot 'build.ps1') -Configuration $Configuration -DotnetPath $dotnet

& $dotnet test $coreTests -c $Configuration --no-build --no-restore -m:1 `
    -p:UseSharedCompilation=false -p:MSBuildNodeReuse=false
if ($LASTEXITCODE -ne 0) { throw 'Core/CLI tests failed.' }

# Keep the WPF test host isolated from every other test process.
& $dotnet test $appTests -c $Configuration --no-build --no-restore -m:1 `
    -p:UseSharedCompilation=false -p:MSBuildNodeReuse=false `
    --blame-hang --blame-hang-timeout 3m
if ($LASTEXITCODE -ne 0) { throw 'WPF application tests failed.' }
