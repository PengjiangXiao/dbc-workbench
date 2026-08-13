[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$DotnetPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot 'DBCWorkbench.sln'

if ([string]::IsNullOrWhiteSpace($DotnetPath)) { $DotnetPath = $env:DBC_WORKBENCH_DOTNET }
if ([string]::IsNullOrWhiteSpace($DotnetPath) -and (Test-Path 'D:\Application\dotnet\8.0\dotnet.exe')) {
    $DotnetPath = 'D:\Application\dotnet\8.0\dotnet.exe'
}
if ([string]::IsNullOrWhiteSpace($DotnetPath)) {
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -ne $command) { $DotnetPath = $command.Source }
}
if ([string]::IsNullOrWhiteSpace($DotnetPath) -or -not (Test-Path -LiteralPath $DotnetPath -PathType Leaf)) {
    throw 'A .NET 8 SDK was not found. Pass -DotnetPath or set DBC_WORKBENCH_DOTNET.'
}
$dotnet = $DotnetPath

& $dotnet restore $solution
if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed.' }

& $dotnet build $solution -c $Configuration --no-restore -m:1 `
    -p:UseSharedCompilation=false -p:MSBuildNodeReuse=false
if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }
