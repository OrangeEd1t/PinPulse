param(
    [ValidateSet("x86", "x64")]
    [string]$Platform = "x86"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'scripts\build-paths.ps1')
$outDir = New-PinPulseTestDirectory
Write-Host "Test workspace: $outDir"
$out = Join-Path $outDir "RegressionTests-$Platform.exe"
& (Join-Path $root 'build-managed.ps1') -Platform $Platform -OutputPath $out `
    -TestSource (Join-Path $PSScriptRoot 'RegressionTests.cs') -StartupObject 'PinPulse.RegressionTests'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'template-cases.json') -Destination $outDir -Force
& $out
if ($LASTEXITCODE -ne 0) { throw "Regression tests failed." }
Remove-PinPulseTestDirectory $outDir
