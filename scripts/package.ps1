[CmdletBinding()]
param(
    [string]$DotnetPath,
    [string]$ISCCPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$artifactsRoot = Join-Path $repoRoot 'artifacts'
$publishRoot = Join-Path $artifactsRoot 'publish\win-x64'
$cliPublishRoot = Join-Path $publishRoot 'cli'
$installerOutputRoot = Join-Path $artifactsRoot 'installer'
$installerPath = Join-Path $installerOutputRoot 'DBC-Workbench-Setup-x64.exe'
$portableZipPath = Join-Path $installerOutputRoot 'DBC-Workbench-win-x64-portable.zip'
$linuxCliPublishRoot = Join-Path $artifactsRoot 'publish\cli-linux-x64'
$linuxCliTarPath = Join-Path $installerOutputRoot 'DBC-Workbench-cli-linux-x64.tar.gz'
$appProject = Join-Path $repoRoot 'src\DbcWorkbench.App\DbcWorkbench.App.csproj'
$cliProject = Join-Path $repoRoot 'src\DbcWorkbench.Cli\DbcWorkbench.Cli.csproj'
$smokeScript = Join-Path $PSScriptRoot 'smoke.ps1'
$installerScript = Join-Path $repoRoot 'installer\DBCWorkbench.iss'

function Resolve-RequiredTool {
    param(
        [Parameter(Mandatory = $true)][string]$DisplayName,
        [string]$ParameterValue,
        [Parameter(Mandatory = $true)][string]$EnvironmentVariable,
        [Parameter(Mandatory = $true)][string]$DefaultPath,
        [Parameter(Mandatory = $true)][string]$CommandName
    )

    $candidates = @()
    if (-not [string]::IsNullOrWhiteSpace($ParameterValue)) {
        $candidates += [PSCustomObject]@{ Source = 'parameter'; Path = $ParameterValue }
    }

    $environmentValue = [Environment]::GetEnvironmentVariable($EnvironmentVariable)
    if (-not [string]::IsNullOrWhiteSpace($environmentValue)) {
        $candidates += [PSCustomObject]@{ Source = "environment variable $EnvironmentVariable"; Path = $environmentValue }
    }

    $candidates += [PSCustomObject]@{ Source = 'local default'; Path = $DefaultPath }

    $attempted = @()
    foreach ($candidate in $candidates) {
        $attempted += "$($candidate.Source)='$($candidate.Path)'"
        if (Test-Path -LiteralPath $candidate.Path -PathType Leaf) {
            $resolved = (Resolve-Path -LiteralPath $candidate.Path).Path
            Write-Host "${DisplayName}: $resolved ($($candidate.Source))"
            return $resolved
        }
    }

    $command = Get-Command $CommandName -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -ne $command) {
        Write-Host "${DisplayName}: $($command.Source) (PATH)"
        return $command.Source
    }

    throw "$DisplayName was not found. Tried $($attempted -join ', ') and PATH command '$CommandName'."
}

function Remove-PackageDirectory {
    param([Parameter(Mandatory = $true)][string]$Path)

    $resolvedArtifactsRoot = [System.IO.Path]::GetFullPath($artifactsRoot).TrimEnd('\')
    $resolvedTarget = [System.IO.Path]::GetFullPath($Path).TrimEnd('\')
    if (-not $resolvedTarget.StartsWith($resolvedArtifactsRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean a path outside the artifacts directory: $resolvedTarget"
    }

    if (Test-Path -LiteralPath $resolvedTarget) {
        Remove-Item -LiteralPath $resolvedTarget -Recurse -Force
    }
    New-Item -ItemType Directory -Path $resolvedTarget -Force | Out-Null
}

function Invoke-Checked {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$FailureMessage
    )

    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$FailureMessage (exit code $LASTEXITCODE)."
    }
}

function Assert-SelfContainedRuntimeConfig {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Runtime configuration was not produced: $Path"
    }

    $document = Get-Content -Raw -Encoding UTF8 -LiteralPath $Path | ConvertFrom-Json
    if ($null -eq $document.runtimeOptions) {
        throw "runtimeOptions is missing from: $Path"
    }

    $propertyNames = @($document.runtimeOptions.PSObject.Properties.Name)
    foreach ($frameworkProperty in @('framework', 'frameworks')) {
        if ($propertyNames -contains $frameworkProperty) {
            throw "Framework-dependent property runtimeOptions.$frameworkProperty is present in: $Path"
        }
    }

    if ($propertyNames -notcontains 'includedFrameworks' -or
        @($document.runtimeOptions.includedFrameworks).Count -eq 0) {
        throw "runtimeOptions.includedFrameworks is missing or empty in: $Path"
    }
}

function Assert-RequiredFiles {
    param(
        [Parameter(Mandatory = $true)][string]$Directory,
        [Parameter(Mandatory = $true)][string[]]$FileNames
    )

    foreach ($fileName in $FileNames) {
        $path = Join-Path $Directory $fileName
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Required publish file is missing: $path"
        }
    }
}

$dotnet = Resolve-RequiredTool `
    -DisplayName '.NET SDK' `
    -ParameterValue $DotnetPath `
    -EnvironmentVariable 'DBC_WORKBENCH_DOTNET' `
    -DefaultPath 'D:\Application\dotnet\dotnet.exe' `
    -CommandName 'dotnet'
$iscc = Resolve-RequiredTool `
    -DisplayName 'Inno Setup compiler' `
    -ParameterValue $ISCCPath `
    -EnvironmentVariable 'DBC_WORKBENCH_INNO' `
    -DefaultPath 'D:\Application\InnoSetup\ISCC.exe' `
    -CommandName 'ISCC'

foreach ($requiredSource in @($appProject, $cliProject, $smokeScript, $installerScript)) {
    if (-not (Test-Path -LiteralPath $requiredSource -PathType Leaf)) {
        throw "Required source file is missing: $requiredSource"
    }
}

Remove-PackageDirectory -Path $publishRoot
Remove-PackageDirectory -Path $installerOutputRoot
New-Item -ItemType Directory -Path $cliPublishRoot -Force | Out-Null

Invoke-Checked -FilePath $dotnet -FailureMessage 'DBC Workbench GUI publish failed' -Arguments @(
    'publish', $appProject,
    '--configuration', 'Release',
    '--runtime', 'win-x64',
    '--self-contained', 'true',
    '--output', $publishRoot,
    '--nologo',
    '-p:PublishSingleFile=false'
)
Invoke-Checked -FilePath $dotnet -FailureMessage 'DBC Workbench CLI publish failed' -Arguments @(
    'publish', $cliProject,
    '--configuration', 'Release',
    '--runtime', 'win-x64',
    '--self-contained', 'true',
    '--output', $cliPublishRoot,
    '--nologo',
    '-p:PublishSingleFile=false'
)

$cliShim = Join-Path $cliPublishRoot 'dbc-workbench.cmd'
[System.IO.File]::WriteAllText(
    $cliShim,
    '@echo off' + "`r`n" + '"%~dp0DbcWorkbench.Cli.exe" %*' + "`r`n",
    [System.Text.Encoding]::ASCII)

Assert-RequiredFiles -Directory $publishRoot -FileNames @(
    'DBCWorkbench.exe',
    'DBCWorkbench.dll',
    'DBCWorkbench.runtimeconfig.json',
    'coreclr.dll',
    'hostpolicy.dll',
    'System.Private.CoreLib.dll',
    'PresentationFramework.dll',
    'PresentationNative_cor3.dll',
    'wpfgfx_cor3.dll'
)
Assert-RequiredFiles -Directory $cliPublishRoot -FileNames @(
    'DbcWorkbench.Cli.exe',
    'DbcWorkbench.Cli.dll',
    'DbcWorkbench.Cli.runtimeconfig.json',
    'dbc-workbench.cmd',
    'coreclr.dll',
    'hostpolicy.dll',
    'System.Private.CoreLib.dll'
)
Assert-SelfContainedRuntimeConfig -Path (Join-Path $publishRoot 'DBCWorkbench.runtimeconfig.json')
Assert-SelfContainedRuntimeConfig -Path (Join-Path $cliPublishRoot 'DbcWorkbench.Cli.runtimeconfig.json')

$smokeRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("dbc-workbench-package-smoke-" + [guid]::NewGuid().ToString('N'))
$isolatedPublishRoot = Join-Path $smokeRoot 'win-x64'
New-Item -ItemType Directory -Path $isolatedPublishRoot -Force | Out-Null
try {
    Get-ChildItem -LiteralPath $publishRoot -Force | Copy-Item -Destination $isolatedPublishRoot -Recurse -Force
    & $smokeScript `
        -Configuration Release `
        -AppPath (Join-Path $isolatedPublishRoot 'DBCWorkbench.exe') `
        -CliPath (Join-Path $isolatedPublishRoot 'cli\DbcWorkbench.Cli.exe')
}
finally {
    if (Test-Path -LiteralPath $smokeRoot) {
        Remove-Item -LiteralPath $smokeRoot -Recurse -Force
    }
}

Invoke-Checked -FilePath $iscc -FailureMessage 'Inno Setup compilation failed' -Arguments @($installerScript)
if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
    throw "Installer was not produced at the required path: $installerPath"
}

$installer = Get-Item -LiteralPath $installerPath
if ($installer.Length -le 0) {
    throw "Installer is empty: $installerPath"
}
$installerHash = Get-FileHash -Algorithm SHA256 -LiteralPath $installerPath

# Portable green zip (win-x64) for corporate IT-locked PCs
$portableStageRoot = Join-Path $artifactsRoot 'publish\portable-stage'
Remove-PackageDirectory -Path $portableStageRoot
Copy-Item -Path (Join-Path $publishRoot '*') -Destination $portableStageRoot -Recurse -Force
Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination $portableStageRoot -Force
Copy-Item -LiteralPath (Join-Path $repoRoot 'THIRD_PARTY_NOTICES.md') -Destination $portableStageRoot -Force
Copy-Item -Path (Join-Path $repoRoot 'licenses') -Destination (Join-Path $portableStageRoot 'licenses') -Recurse -Force
Compress-Archive -Path (Join-Path $portableStageRoot '*') -DestinationPath $portableZipPath -Force
$portableZip = Get-Item -LiteralPath $portableZipPath
$portableZipHash = Get-FileHash -Algorithm SHA256 -LiteralPath $portableZipPath

# Cross-platform self-contained linux-x64 CLI for CI/CD pipelines
Remove-PackageDirectory -Path $linuxCliPublishRoot
Invoke-Checked -FilePath $dotnet -FailureMessage 'DBC Workbench Linux CLI publish failed' -Arguments @(
    'publish', $cliProject,
    '--configuration', 'Release',
    '--runtime', 'linux-x64',
    '--self-contained', 'true',
    '--output', $linuxCliPublishRoot,
    '--nologo',
    '-p:PublishSingleFile=false'
)
Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination $linuxCliPublishRoot -Force
Copy-Item -LiteralPath (Join-Path $repoRoot 'THIRD_PARTY_NOTICES.md') -Destination $linuxCliPublishRoot -Force
$tarExe = Get-Command 'tar.exe' -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
if (-not $tarExe) { $tarExe = 'tar' }
Invoke-Checked -FilePath $tarExe -FailureMessage 'Linux CLI tarball creation failed' -Arguments @(
    '-czf', $linuxCliTarPath,
    '-C', $linuxCliPublishRoot,
    '.'
)
$linuxCliTar = Get-Item -LiteralPath $linuxCliTarPath
$linuxCliTarHash = Get-FileHash -Algorithm SHA256 -LiteralPath $linuxCliTarPath

Write-Host ''
Write-Host 'DBC Workbench package completed.'
Write-Host "Installer: $($installer.FullName)"
Write-Host "SizeBytes: $($installer.Length)"
Write-Host "SHA256: $($installerHash.Hash)"
Write-Host "PortableZip: $($portableZip.FullName)"
Write-Host "PortableSizeBytes: $($portableZip.Length)"
Write-Host "PortableSHA256: $($portableZipHash.Hash)"
Write-Host "LinuxCliTar: $($linuxCliTar.FullName)"
Write-Host "LinuxCliSizeBytes: $($linuxCliTar.Length)"
Write-Host "LinuxCliSHA256: $($linuxCliTarHash.Hash)"
