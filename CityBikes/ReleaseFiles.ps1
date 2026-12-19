# Package a previously tested stage without running the compiler again.
# Rebuilding would produce a new set of native libraries and a different hash.
function New-CityBikesStagedArchive {
    param([Parameter(Mandatory)][string]$ReleaseRoot)

    $stage = Join-Path $ReleaseRoot 'City Bikes'
    $manifest = Get-Content -LiteralPath (Join-Path $ReleaseRoot 'package-manifest.json') -Raw | ConvertFrom-Json
    $expected = @((Get-CityBikesRuntimeFiles)) + @('LICENSE','ARTWORK.md','PLAYER_GUIDE.md','CHANGELOG.md','INSTALL.txt')
    $files = @{}
    foreach ($item in $manifest) {
        $relative = $item.file.Replace('/','\')
        if ($relative -cnotin $expected -or $item.bytes -le 0) { throw 'Unexpected package manifest entry.' }
        $files.Add($relative,$item.sha256)
    }
    if ($files.Count -ne $expected.Count -or
        -not (Test-CityBikesBuildManifest -Manifest $files -TargetPath $stage -Exact)) {
        throw 'Candidate content no longer matches the staged package manifest.'
    }
    Assert-CityBikesPortablePackage $stage
    $assembly = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $stage 'BikesharePrototype.dll'))
    $version = $assembly.Version.ToString(3)
    $output = Join-Path $ReleaseRoot "City-Bikes-$version.zip"
    if (Test-Path -LiteralPath $output) { throw 'A distribution archive already exists in this stage.' }
    $tempZip = Join-Path $ReleaseRoot ('pending-' + [guid]::NewGuid().ToString('N') + '.zip')
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($stage,$tempZip,[IO.Compression.CompressionLevel]::Optimal,$true)
    $archive = [IO.Compression.ZipFile]::OpenRead($tempZip)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        foreach ($file in $archive.Entries) {
            $entry = $file.FullName.Replace('/','\')
            if (-not $entry.StartsWith('City Bikes\',[StringComparison]::Ordinal)) { throw 'Invalid archive root.' }
            $relative = $entry.Substring('City Bikes\'.Length)
            $stream = $file.Open()
            try { $digest = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
            finally { $stream.Dispose() }
            if ($files[$relative] -ne $digest) { throw 'Archived payload does not match the tested package.' }
            $files.Remove($relative)
        }
        if ($files.Count) { throw 'Archive is incomplete.' }
    } finally {
        $archive.Dispose()
        $sha.Dispose()
    }
    [IO.File]::Move($tempZip,$output)
    Write-Output "Created and verified local archive $output"
}

# Burst links the Mac library with its absolute scratch path as LC_ID_DYLIB.
# Only change this string in the staged, unsigned x64 image. Leave executable
# sections, dependencies, offsets, and the compiler's original output alone.
function Set-CityBikesMacInstallName {
    param([Parameter(Mandatory)][string]$Path)

    $file = Get-Item -LiteralPath $Path
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    if ($bytes.Length -lt 32 -or [BitConverter]::ToUInt32($bytes,0) -ne [uint32]0xfeedfacfL -or
        [BitConverter]::ToUInt32($bytes,4) -ne 0x01000007 -or [BitConverter]::ToUInt32($bytes,12) -ne 6) {
        throw 'Expected a little-endian x64 Mach-O dynamic library.'
    }
    $count = [BitConverter]::ToUInt32($bytes,16)
    $end = 32L + [BitConverter]::ToUInt32($bytes,20)
    if ($end -gt $bytes.Length) { throw 'Invalid Mach-O header size.' }
    $offset = 32
    $nameOffset = $null
    for ($i = 0; $i -lt $count; $i++) {
        if ($offset + 8 -gt $end) { throw 'Truncated Mach-O command.' }
        $type = [BitConverter]::ToUInt32($bytes,$offset)
        $size = [BitConverter]::ToUInt32($bytes,($offset + 4))
        if ($size -lt 8 -or $size % 8 -ne 0 -or $offset + $size -gt $end) {
            throw 'Invalid Mach-O command length.'
        }
        if ($type -eq 0x1d) { throw 'Cannot relocate a signed Mac library.' }
        if ($type -eq 0x0d) {
            if ($null -ne $nameOffset -or $size -lt 32 -or [BitConverter]::ToUInt32($bytes,($offset + 8)) -ne 24) {
                throw 'Unexpected Mac library identifier.'
            }
            $nameOffset = $offset + 24
            $nameLength = $size - 24
        }
        $offset += $size
    }
    if ($offset -ne $end -or $null -eq $nameOffset) { throw 'Missing Mac library identifier.' }
    $name = [Text.Encoding]::UTF8.GetString($bytes,$nameOffset,$nameLength).TrimEnd([char]0)
    if ($bytes[$nameOffset + $nameLength - 1] -ne 0 -or $name.Contains([char]0) -or
        ($name -split '[\\/]')[-1] -cne $file.Name) { throw 'Unexpected Mac library name.' }
    $relative = [Text.Encoding]::UTF8.GetBytes('@rpath/' + $file.Name)
    if ($relative.Length -ge $nameLength) { throw 'Mac library identifier does not fit.' }
    [Array]::Clear($bytes,$nameOffset,$nameLength)
    $relative.CopyTo($bytes,$nameOffset)
    [IO.File]::WriteAllBytes($file.FullName,$bytes)
}

function Assert-CityBikesThumbnail {
    param([Parameter(Mandatory)][string]$Path)

    $png = [IO.File]::ReadAllBytes($Path)
    if ($png.Length -lt 33 -or [BitConverter]::ToString($png,0,16) -ne '89-50-4E-47-0D-0A-1A-0A-00-00-00-0D-49-48-44-52') {
        throw 'The listing thumbnail must be a PNG with an IHDR header.'
    }
    $width = [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($png,16))
    $height = [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($png,20))
    if ($width -lt 512 -or $width -ne $height) { throw 'Expected square listing art at least 512 pixels wide.' }
}

function Assert-CityBikesPortablePackage {
    param([Parameter(Mandatory)][string]$Directory)

    foreach ($file in Get-ChildItem -LiteralPath $Directory -File -Recurse -Force) {
        $bytes = [IO.File]::ReadAllBytes($file.FullName)
        $ascii = [Text.Encoding]::UTF8.GetString($bytes)
        if ($file.Name -eq 'BikesharePrototype.dll' -and
            $ascii.Replace([string][char]0, '') -match 'distribution-fault-test\.json|test_fault_injected|loseLoadedVan') {
            throw 'Development fault controls found in public release.'
        }
        # Also catch UTF-16 path strings at either alignment in native and managed DLLs.
        if ($ascii.Replace([string][char]0, '') -match '(?i)[a-z]:[\\/]+Users[\\/]+|/(Users|home)/[^/\s]+/|[\\/]\.codex[\\/]') {
            throw "Build-machine path found in $($file.Name). No archive was created."
        }
    }
}
