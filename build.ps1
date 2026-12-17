param(
    [ValidateSet("x86", "x64", "anycpu")]
    [string]$Platform = "x64",
    [string]$OutputPath,
    [string]$ZigPath,
    [switch]$Managed
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
if ($Managed) {
    & (Join-Path $root 'build-managed.ps1') -Platform $Platform -OutputPath $OutputPath
    return
}
if ($Platform -ne 'x64') { throw 'The native build requires x64 (Zig 0.13 x86 C++ exception handling is unsupported). Use -Managed for x86 or anycpu.' }
. (Join-Path $root 'scripts\build-paths.ps1')
$ZigPath = Resolve-PinPulseZig $ZigPath
$out = if ($OutputPath) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath) } else { Join-Path $root 'bin\app\PinPulse.exe' }
$outDir = Split-Path -Parent $out
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$buildDir = Join-Path ([IO.Path]::GetTempPath()) ('PinPulse-build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $buildDir | Out-Null
$resource = Join-Path $buildDir 'icon.res'
$linkedExe = Join-Path $buildDir (Split-Path -Leaf $out)
try {
    Push-Location (Join-Path $root 'native')
    try {
        & $ZigPath rc /fo $resource PinPulse.rc
        if ($LASTEXITCODE -ne 0) { throw 'Resource compilation failed.' }
        & $ZigPath c++ -target x86_64-windows-gnu -std=c++17 -Oz -fno-rtti -DNDEBUG -DUNICODE -D_UNICODE -D_WIN32_WINNT=0x0603 -static -municode '-Wl,--subsystem,windows' '-Wl,--strip-all' Core.cpp HardwareMonitor.cpp WinMain.cpp $resource -o $linkedExe -lpdh -lwinhttp -lgdiplus -lshlwapi -lshell32 -lole32 -luuid -lcomctl32 -lgdi32 -luser32 -ladvapi32 -ldwmapi
        if ($LASTEXITCODE -ne 0) { throw 'Native compilation failed.' }
    } finally {
        Pop-Location
    }
    Move-Item -LiteralPath $linkedExe -Destination $out -Force
} finally {
    Get-ChildItem -LiteralPath $buildDir -File -Force | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
    [IO.Directory]::Delete($buildDir)
}
& (Join-Path $root 'build-managed.ps1') -Platform x64 -OutputPath (Join-Path $outDir 'PinPulse.Settings.exe')
Write-Host "Built native monitor: $out"
Write-Host "Settings helper: $(Join-Path $outDir 'PinPulse.Settings.exe')"
