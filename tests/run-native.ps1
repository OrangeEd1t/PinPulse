param(
    [ValidateSet('x64')]
    [string]$Platform = 'x64',
    [string]$ZigPath
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$ZigPath) {
    $zigCommand = Get-Command zig -ErrorAction SilentlyContinue
    $ZigPath = if ($zigCommand) { $zigCommand.Source } else { Join-Path $root 'bin\tools\zig-windows-x86_64-0.13.0\zig.exe' }
}
$target = if ($Platform -eq 'x86') { 'x86-windows-gnu' } else { 'x86_64-windows-gnu' }
$outDir = Join-Path $root "bin\native-$Platform"
$testExe = Join-Path $root "bin\tests\NativeTests-$Platform.exe"
New-Item -ItemType Directory -Path (Split-Path -Parent $testExe) -Force | Out-Null
& (Join-Path $root 'build.ps1') -Platform $Platform -OutputPath (Join-Path $outDir 'PinPulse.exe') -ZigPath $ZigPath
& $ZigPath c++ -target $target -std=c++17 -Oz -fno-rtti -DNDEBUG -DUNICODE -D_UNICODE -D_WIN32_WINNT=0x0603 -static (Join-Path $root 'native\Core.cpp') (Join-Path $PSScriptRoot 'NativeTests.cpp') -o $testExe -lwinhttp -lgdiplus -lshlwapi -lshell32 -lole32 -luuid -lgdi32 -luser32
if ($LASTEXITCODE -ne 0) { throw 'Native test compilation failed.' }
python (Join-Path $PSScriptRoot 'native-integration.py') $testExe (Join-Path $outDir 'PinPulse.exe')
if ($LASTEXITCODE -ne 0) { throw 'Native integration checks failed.' }
