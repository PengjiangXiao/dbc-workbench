[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$CliPath,
    [string]$AppPath,
    [string]$GccPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$gcc = $GccPath
if ([string]::IsNullOrWhiteSpace($gcc)) { $gcc = $env:DBC_WORKBENCH_GCC }
if ([string]::IsNullOrWhiteSpace($gcc)) {
    $command = Get-Command gcc -ErrorAction SilentlyContinue
    if ($null -ne $command) { $gcc = $command.Source }
}
if ([string]::IsNullOrWhiteSpace($gcc) -and (Test-Path 'D:\Application\msys64\ucrt64\bin\gcc.exe')) {
    $gcc = 'D:\Application\msys64\ucrt64\bin\gcc.exe'
}

if ([string]::IsNullOrWhiteSpace($CliPath)) {
    $CliPath = Join-Path $repoRoot "src\DbcWorkbench.Cli\bin\$Configuration\net8.0\DbcWorkbench.Cli.exe"
}
if ([string]::IsNullOrWhiteSpace($AppPath)) {
    $AppPath = Join-Path $repoRoot "src\DbcWorkbench.App\bin\$Configuration\net8.0-windows8.0\DBCWorkbench.exe"
}
foreach ($required in @($CliPath, $AppPath, $gcc)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) { throw "Required file not found: $required" }
}

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("dbc-workbench-smoke-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempRoot | Out-Null

function Invoke-Cli {
    param(
        [Parameter(Position = 0, ValueFromRemainingArguments = $true)][string[]]$Arguments,
        [Parameter()][int[]]$AllowedExitCodes = @(0)
    )
    & $CliPath @Arguments
    if ($LASTEXITCODE -notin $AllowedExitCodes) {
        throw "CLI failed ($LASTEXITCODE): $($Arguments -join ' ')"
    }
}

try {
    $a = Join-Path $tempRoot 'a.dbc'
    $b = Join-Path $tempRoot 'b.dbc'
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [IO.File]::WriteAllText($a, @'
VERSION ""
BU_: ECU Receiver
BO_ 256 Status: 8 ECU
 SG_ Value : 0|8@1+ (1,0) [0|255] "count" Receiver
'@, $utf8)
    [IO.File]::WriteAllText($b, @'
VERSION ""
BU_: ECU2 Receiver
BO_ 512 Control: 8 ECU2
 SG_ Command : 0|8@1+ (1,0) [0|255] "count" Receiver
'@, $utf8)

    Invoke-Cli --help
    Invoke-Cli check $a
    Invoke-Cli -AllowedExitCodes @(0, 2) diff $a $b --md (Join-Path $tempRoot 'diff.md')
    Invoke-Cli export $a --md (Join-Path $tempRoot 'matrix.md')

    $cOut = Join-Path $tempRoot 'cgen'
    Invoke-Cli gen-c $a --out $cOut
    $header = Get-ChildItem -LiteralPath $cOut -Filter '*.h' | Select-Object -First 1
    if ($null -eq $header) { throw 'gen-c did not create a header.' }
    $headerText = Get-Content -Raw -LiteralPath $header.FullName
    if ($headerText -notmatch 'DBC_WORKBENCH_' -or $headerText -match '(?i)easydbc') {
        throw 'Generated C branding contract failed.'
    }
    $main = Join-Path $cOut 'main.c'
    [IO.File]::WriteAllText($main, "#include `"$($header.Name)`"`nint main(void) { return 0; }`n", $utf8)
    & $gcc -std=c11 -Wall -Wextra -Werror $main -o (Join-Path $cOut 'smoke.exe')
    if ($LASTEXITCODE -ne 0) { throw 'Generated C header failed strict GCC compilation.' }

    $xlsx = Join-Path $tempRoot 'matrix.xlsx'
    $imported = Join-Path $tempRoot 'imported.dbc'
    $merged = Join-Path $tempRoot 'merged.dbc'
    $gb18030 = Join-Path $tempRoot 'gb18030.dbc'
    Invoke-Cli excel-export $a --out $xlsx
    Invoke-Cli excel-import $xlsx --out $imported
    Invoke-Cli merge $a $b --out $merged
    Invoke-Cli convert $a --encoding GB18030 --out $gb18030
    Invoke-Cli check $imported
    Invoke-Cli check $merged
    Invoke-Cli check $gb18030

    $app = Start-Process -FilePath $AppPath -PassThru
    try {
        $deadline = (Get-Date).AddSeconds(15)
        do {
            Start-Sleep -Milliseconds 250
            $app.Refresh()
        } while (-not $app.HasExited -and [string]::IsNullOrWhiteSpace($app.MainWindowTitle) -and (Get-Date) -lt $deadline)
        if ($app.HasExited) { throw "GUI exited during startup with code $($app.ExitCode)." }
        if ($app.MainWindowTitle -ne 'DBC Workbench' -or -not $app.Responding -or $app.MainWindowHandle -eq 0) {
            throw 'GUI startup contract failed.'
        }
    }
    finally {
        if (-not $app.HasExited) {
            Stop-Process -Id $app.Id -Force
            $app.WaitForExit()
        }
    }

    Write-Host 'DBC Workbench smoke test passed.'
}
finally {
    if (Test-Path -LiteralPath $tempRoot) { Remove-Item -LiteralPath $tempRoot -Recurse -Force }
}
