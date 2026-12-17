param(
    [ValidateSet('x64')]
    [string]$Platform = 'x64',
    [string]$ZigPath
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'scripts\build-paths.ps1')
$ZigPath = Resolve-PinPulseZig $ZigPath
$outDir = New-PinPulseTestDirectory
Write-Host "Test workspace: $outDir"
$monitorExe = Join-Path $outDir 'PinPulse.exe'
$testExe = Join-Path $outDir "NativeTests-$Platform.exe"
& (Join-Path $root 'build.ps1') -Platform $Platform -OutputPath $monitorExe -ZigPath $ZigPath
& $ZigPath c++ -target x86_64-windows-gnu -std=c++17 -Oz -fno-rtti -DNDEBUG -DUNICODE -D_UNICODE -D_WIN32_WINNT=0x0603 -static (Join-Path $root 'native\Core.cpp') (Join-Path $root 'native\HardwareMonitor.cpp') (Join-Path $PSScriptRoot 'NativeTests.cpp') -o $testExe -lpdh -lwinhttp -lgdiplus -lshlwapi -lshell32 -lole32 -luuid -lgdi32 -luser32
if ($LASTEXITCODE -ne 0) { throw 'Native test compilation failed.' }
$parityExe = Join-Path $outDir 'RenderParityTests.exe'
& (Join-Path $root 'build-managed.ps1') -Platform x64 -OutputPath $parityExe `
    -TestSource (Join-Path $PSScriptRoot 'RenderParityTests.cs') -StartupObject 'PinPulse.RenderParityTests'
python (Join-Path $PSScriptRoot 'native-integration.py') $testExe $monitorExe $parityExe
if ($LASTEXITCODE -ne 0) { throw 'Native integration checks failed.' }
Remove-PinPulseTestDirectory $outDir
