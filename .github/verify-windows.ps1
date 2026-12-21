#Requires -Version 7.0
# Build unsigned packages for CI verification only. No release uploads.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
$cache = Join-Path $root '.build/ci'
$null = New-Item -ItemType Directory -Path $cache -Force

# Read the pinned v1.10.1 mouse client as data from the archived portable
# package. Never execute the package or load it into the application domain.
$archive = Join-Path $root '便携版/随手投屏 v1.15.2.exe'
if ((Get-FileHash -LiteralPath $archive).Hash -ne 'F1D6FB6D5E82A0BAB170B6A912A3ABDFA295B7AE3F6DD08F0984531B8F20C9F7') {
    throw 'Unexpected portable archive. Review the dependency before changing the pin.'
}
$pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($archive))
try {
    $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    $rva = $pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress
    $found = $false
    foreach ($handle in $metadata.ManifestResources) {
        $item = $metadata.GetManifestResource($handle)
        if ($metadata.GetString($item.Name) -ne 'scrcpy-smooth.exe') { continue }
        if (!$item.Implementation.IsNil) { throw 'Expected embedded client' }
        $reader = $pe.GetSectionData($rva).GetReader()
        $reader.Offset = [int]$item.Offset
        $length = $reader.ReadInt32()
        if ($length -le 0 -or $length -gt $reader.RemainingBytes) { throw 'Invalid resource size' }
        [IO.File]::WriteAllBytes((Join-Path $cache 'scrcpy-smooth.exe'), $reader.ReadBytes($length))
        $found = $true
        break
    }
    if (!$found) { throw 'Archived client missing' }
} finally {
    $pe.Dispose()
}

# build.ps1 also checks the extracted client's SHA-256 and refuses to rebuild it.
& ./build.ps1 -Cache $cache -UseArchivedClient -Package
$files = @(Get-ChildItem -LiteralPath $root -Filter '随手投屏 v*.exe' -File)
$files += @(Get-ChildItem -LiteralPath $cache -Filter '随手投屏 v*' -File)
if ($files.Count -ne 3) { throw 'Expected the main executable, portable ZIP and installer' }
$files | Get-FileHash | Format-List Hash, Path
