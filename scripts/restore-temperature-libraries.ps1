param(
    [Parameter(Mandatory)] [string]$Platform,
    [Parameter(Mandatory)] [string]$OutputDirectory,
    [Parameter(Mandatory)] [string]$Executable
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.IO.Compression.FileSystem
. (Join-Path $PSScriptRoot 'build-paths.ps1')
$packages = (Import-PowerShellDataFile (Join-Path $PSScriptRoot 'temperature-packages.psd1')).Packages
$cache = Join-Path $pinPulseBuildCache 'temperature-packages'
New-Item -ItemType Directory -Path $cache -Force | Out-Null

function Save-Entry($zip, [string]$entryName, [string]$destination, [switch]$Shared) {
    $entry = $zip.GetEntry($entryName)
    if (!$entry) { throw "Missing $entryName in $($zip)" }
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    $staged = "$destination.$([Guid]::NewGuid().ToString('N')).tmp"
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $staged, $false)
        if ($Shared) {
            try { [IO.File]::Move($staged, $destination) }
            catch [IO.IOException] { if (!(Test-Path -LiteralPath $destination -PathType Leaf)) { throw } }
        }
        else { Move-Item -LiteralPath $staged -Destination $destination -Force }
    }
    finally {
        if (Test-Path -LiteralPath $staged) { Remove-Item -LiteralPath $staged }
    }
}

$archives = @{}
foreach ($package in $packages) {
    $name = "$($package.Id).$($package.Version)"
    $archive = Join-Path $cache "$name.nupkg"
    if (!(Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive).Hash -ne $package.Hash) {
        $download = Join-Path $cache "$name.$([Guid]::NewGuid().ToString('N')).download"
        $urls = @(
            "https://api.nuget.org/v3-flatcontainer/$($package.Id)/$($package.Version)/$name.nupkg",
            "https://globalcdn.nuget.org/packages/$name.nupkg"
        )
        try {
            foreach ($url in $urls) {
                try {
                    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $download -TimeoutSec 90
                    if ((Get-FileHash -LiteralPath $download).Hash -ne $package.Hash) { throw "Unexpected SHA-256 for $name" }
                    break
                }
                catch { if ($url -eq $urls[-1]) { throw } }
            }
            try { Move-Item -LiteralPath $download -Destination $archive -Force }
            catch {
                if (!(Test-Path -LiteralPath $archive -PathType Leaf) -or (Get-FileHash -LiteralPath $archive).Hash -ne $package.Hash) { throw }
            }
        }
        finally {
            if (Test-Path -LiteralPath $download) { Remove-Item -LiteralPath $download }
        }
    }
    $archives[$package.Id] = $archive
}

[xml]$config = @'
<configuration>
  <startup><supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.7.2" /></startup>
  <runtime><assemblyBinding xmlns="urn:schemas-microsoft-com:asm.v1" /></runtime>
</configuration>
'@
$bindings = $config.SelectSingleNode("//*[local-name()='assemblyBinding']")
$privatePath = 'sensors\common'
if ($Platform -ne 'anycpu') {
    $privatePath += ";sensors\$Platform"
}
$probing = $config.CreateElement('probing', $bindings.NamespaceURI)
$probing.SetAttribute('privatePath', $privatePath)
[void]$bindings.AppendChild($probing)

$dependencies = Join-Path $OutputDirectory 'sensors\common'
$platforms = if ($Platform -eq 'anycpu') { @('x86', 'x64') } else { @($Platform) }
foreach ($package in $packages) {
    $zip = [IO.Compression.ZipFile]::OpenRead($archives[$package.Id])
    try {
        if ($package.Reference) {
            $reference = Join-Path $cache "$($package.Id).$($package.Hash).ref.dll"
            if (!(Test-Path -LiteralPath $reference -PathType Leaf)) {
                Save-Entry $zip $package.Reference $reference -Shared
            }
            foreach ($architecture in $platforms) {
                $directory = Join-Path $OutputDirectory "sensors\$architecture"
                Save-Entry $zip ($package.Asset -replace '\{arch\}', $architecture) (Join-Path $directory 'LibreHardwareMonitorLib.dll')
            }
        }
        else {
            $dllPath = Join-Path $dependencies ([IO.Path]::GetFileName($package.Asset))
            Save-Entry $zip $package.Asset $dllPath
            $assembly = [Reflection.AssemblyName]::GetAssemblyName($dllPath)
            $token = $assembly.GetPublicKeyToken()
            if ($token.Count -gt 0) {
                $dependent = $config.CreateElement('dependentAssembly', $bindings.NamespaceURI)
                $identity = $config.CreateElement('assemblyIdentity', $bindings.NamespaceURI)
                $identity.SetAttribute('name', $assembly.Name)
                $identity.SetAttribute('publicKeyToken', [BitConverter]::ToString($token).Replace('-', '').ToLowerInvariant())
                $identity.SetAttribute('culture', 'neutral')
                $redirect = $config.CreateElement('bindingRedirect', $bindings.NamespaceURI)
                $redirect.SetAttribute('oldVersion', "0.0.0.0-$($assembly.Version)")
                $redirect.SetAttribute('newVersion', $assembly.Version.ToString())
                [void]$dependent.AppendChild($identity)
                [void]$dependent.AppendChild($redirect)
                [void]$bindings.AppendChild($dependent)
            }
        }
        if ($package.License) {
            Save-Entry $zip $package.License (Join-Path $OutputDirectory "sensors\licenses\$($package.Id).txt")
        }
    }
    finally { $zip.Dispose() }
}
$config.Save("$Executable.config")
$notices = Join-Path $pinPulseRoot 'THIRD-PARTY-NOTICES.md'
$outputNotices = Join-Path $OutputDirectory 'THIRD-PARTY-NOTICES.md'
if ($notices -ne $outputNotices) { Copy-Item -LiteralPath $notices -Destination $outputNotices -Force }
$reference
