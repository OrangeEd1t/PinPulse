param(
    [ValidateSet("x86", "x64")]
    [string]$Platform = "x86"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root "bin\tests"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$out = Join-Path $outDir "RegressionTests-$Platform.exe"
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$sources = @((Get-ChildItem (Join-Path $root "src\*.cs")).FullName) + (Join-Path $PSScriptRoot "RegressionTests.cs")
& $csc /nologo /optimize+ /target:exe /platform:$Platform /main:PinPulse.RegressionTests /out:$out /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Windows.Forms.dll $sources
if ($LASTEXITCODE -ne 0) { throw "Test compilation failed." }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'template-cases.json') -Destination $outDir -Force
& $out
if ($LASTEXITCODE -ne 0) { throw "Regression tests failed." }
