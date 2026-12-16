param(
    [ValidateSet("x86", "x64", "anycpu")]
    [string]$Platform = "x86",
    [string]$OutputPath,
    [string]$TestSource,
    [string]$StartupObject
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = if ($OutputPath) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath) } else { Join-Path $root "PinPulse.exe" }
$icon = Join-Path $root 'assets\PinPulse.ico'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (!(Test-Path -LiteralPath $csc)) { throw "csc.exe was not found at $csc" }
if (!(Test-Path -LiteralPath $icon)) { throw "Icon was not found at $icon" }

$outputDirectory = Split-Path -Parent $out
if (!(Test-Path -LiteralPath $outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
}

$sensorReference = & (Join-Path $root 'restore-temperature-libraries.ps1') -Platform $Platform -OutputDirectory $outputDirectory -Executable $out
$sources = (Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | Sort-Object Name).FullName
$options = @('/target:winexe')
if ($TestSource) {
    $sources += $TestSource
    $options = @('/target:exe', "/main:$StartupObject")
}
& $csc /nologo /optimize+ /debug- /platform:$Platform /out:$out /win32icon:$icon @options `
    /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll `
    /reference:System.Web.Extensions.dll /reference:System.Windows.Forms.dll /reference:$sensorReference $sources

if ($LASTEXITCODE -ne 0) { throw "Build failed (exit code $LASTEXITCODE)." }

Write-Host "Built $out ($Platform)"
