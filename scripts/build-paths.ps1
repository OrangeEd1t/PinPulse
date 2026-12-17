$pinPulseRoot = Split-Path -Parent $PSScriptRoot
$pinPulseBuildCache = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'PinPulse\build-cache'

function Resolve-PinPulseZig([string]$ZigPath) {
    if (!$ZigPath) {
        $zigCommand = Get-Command zig -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($zigCommand) { return $zigCommand.Source }

        $zigRelativePath = 'tools\zig-windows-x86_64-0.13.0\zig.exe'
        $ZigPath = Join-Path $pinPulseBuildCache $zigRelativePath
        if (!(Test-Path -LiteralPath $ZigPath -PathType Leaf)) {
            $ZigPath = Join-Path (Join-Path $pinPulseRoot 'bin') $zigRelativePath
        }
    }

    if (!(Test-Path -LiteralPath $ZigPath -PathType Leaf)) {
        throw 'Zig 0.13.0 is required. Download from https://ziglang.org/download/ or pass -ZigPath.'
    }
    (Resolve-Path -LiteralPath $ZigPath).ProviderPath
}

function New-PinPulseTestDirectory {
    $testsRoot = Join-Path $pinPulseRoot 'bin\tests'
    $runName = 'run-' + [Guid]::NewGuid().ToString('N')
    New-Item -ItemType Directory -Path (Join-Path $testsRoot $runName) | Select-Object -ExpandProperty FullName
}

function Remove-PinPulseTestDirectory([string]$Directory) {
    $testsRoot = (Resolve-Path -LiteralPath (Join-Path $pinPulseRoot 'bin\tests')).ProviderPath
    $run = Get-Item -LiteralPath $Directory
    if ($run.Parent.FullName -ne $testsRoot -or $run.Name -notmatch '^run-[0-9a-f]{32}$' -or
        ($run.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unexpected test directory: $Directory"
    }
    Remove-Item -LiteralPath $run.FullName -Recurse -Force
}
