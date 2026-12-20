$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\CityBikes\ReleaseFiles.ps1')

function Assert-ReleaseRejection([scriptblock]$Operation, [string]$Expected) {
    try { & $Operation }
    catch {
        if ($_.Exception.Message -notmatch $Expected) { throw }
        return
    }
    throw "Expected release check to reject $Expected"
}

$folder = Join-Path $PSScriptRoot ('..\CityBikes\artifacts\portable-tests\' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $folder | Out-Null
$leaf = 'Fixture.bundle'
$path = Join-Path $folder $leaf
# A synthetic unsigned x64 dylib with a single install-name command.
$bytes = New-Object byte[] 168
$words = @{0=[uint32]0xfeedfacfL;4=0x01000007;12=6;16=1;20=128;32=13;36=128;40=24}
foreach ($offset in $words.Keys) {
    [BitConverter]::GetBytes([uint32]$words[$offset]).CopyTo($bytes,$offset)
}
$synthetic = ('X:' + '\\Users\\fixture\\build\\' + $leaf)
[Text.Encoding]::UTF8.GetBytes($synthetic).CopyTo($bytes,56)
$bytes[161] = 42
[IO.File]::WriteAllBytes($path,$bytes)
Assert-ReleaseRejection { Assert-CityBikesPortablePackage $folder } 'Build-machine path'
Set-CityBikesMacInstallName $path
Assert-CityBikesPortablePackage $folder
$clean = [IO.File]::ReadAllBytes($path)
if ($bytes.Length -ne $clean.Length -or
    [Text.Encoding]::UTF8.GetString($clean,56,104).TrimEnd([char]0) -cne '@rpath/Fixture.bundle') {
    throw 'Expected a portable install name without changing the file size.'
}
for ($i = 0; $i -lt $bytes.Length; $i++) {
    if (($i -lt 56 -or $i -ge 160) -and $bytes[$i] -ne $clean[$i]) { throw 'Unexpected binary change.' }
}
$bytes[32] = 0x1d
[IO.File]::WriteAllBytes($path,$bytes)
Assert-ReleaseRejection { Set-CityBikesMacInstallName $path } 'signed Mac'
$bytes[32] = 13
$bytes[36] = 144
[IO.File]::WriteAllBytes($path,$bytes)
Assert-ReleaseRejection { Set-CityBikesMacInstallName $path } 'command length'
[IO.File]::WriteAllBytes($path,[Text.Encoding]::Unicode.GetBytes($synthetic))
Assert-ReleaseRejection { Assert-CityBikesPortablePackage $folder } 'Build-machine path'
[IO.File]::WriteAllBytes($path,$clean)
$assembly = Join-Path $folder 'BikesharePrototype.dll'
[IO.File]::WriteAllBytes($assembly,[Text.Encoding]::Unicode.GetBytes('test_fault_injected'))
Assert-ReleaseRejection { Assert-CityBikesPortablePackage $folder } 'Development fault'
Write-Output 'PASS: portable package, isolated install name, signed and malformed file guards, public fault exclusion.'
