param(
    [ValidateSet("x86", "x64")]
    [string]$Platform = "x86"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root "bin\tests"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$out = Join-Path $outDir "RegressionTests-$Platform.exe"
& (Join-Path $root 'build-managed.ps1') -Platform $Platform -OutputPath $out `
    -TestSource (Join-Path $PSScriptRoot 'RegressionTests.cs') -StartupObject 'PinPulse.RegressionTests'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'template-cases.json') -Destination $outDir -Force
& $out
if ($LASTEXITCODE -ne 0) { throw "Regression tests failed." }
