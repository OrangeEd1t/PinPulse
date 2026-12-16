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
if (!$ZigPath) {
    $zigCommand = Get-Command zig -ErrorAction SilentlyContinue
    if ($zigCommand) { $ZigPath = $zigCommand.Source }
    else { $ZigPath = Join-Path $root 'bin\tools\zig-windows-x86_64-0.13.0\zig.exe' }
}
if (!(Test-Path -LiteralPath $ZigPath)) {
    throw 'Zig 0.13.0 is required. Download from https://ziglang.org/download/ or pass -ZigPath. No global installation is required.'
}
$out = if ($OutputPath) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath) } else { Join-Path $root 'PinPulse.exe' }
$outDir = Split-Path -Parent $out
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$target = if ($Platform -eq 'x86') { 'x86-windows-gnu' } else { 'x86_64-windows-gnu' }
$resource = Join-Path $root ("bin\native-build\icon-" + [Guid]::NewGuid().ToString("N") + ".res")
New-Item -ItemType Directory -Path (Split-Path -Parent $resource) -Force | Out-Null
Push-Location (Join-Path $root 'native')
try {
    & $ZigPath rc /fo $resource PinPulse.rc
    if ($LASTEXITCODE -ne 0) { throw 'Resource compilation failed.' }
    & $ZigPath c++ -target $target -std=c++17 -Oz -fno-rtti -DNDEBUG -DUNICODE -D_UNICODE -D_WIN32_WINNT=0x0603 -static -municode '-Wl,--subsystem,windows' '-Wl,--strip-all' Core.cpp HardwareMonitor.cpp WinMain.cpp $resource -o $out -lpdh -lwinhttp -lgdiplus -lshlwapi -lshell32 -lole32 -luuid -lcomctl32 -lgdi32 -luser32 -ladvapi32 -ldwmapi
    if ($LASTEXITCODE -ne 0) { throw 'Native compilation failed.' }
} finally {
    Pop-Location
    if (Test-Path -LiteralPath $resource) { Remove-Item -LiteralPath $resource }
}
& (Join-Path $root 'build-managed.ps1') -Platform x86 -OutputPath (Join-Path $outDir 'PinPulse.Settings.exe')
Write-Host "Built native monitor: $out"
Write-Host "Settings helper: $(Join-Path $outDir 'PinPulse.Settings.exe')"
