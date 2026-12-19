[CmdletBinding()]
param([switch]$Archive, [string]$StageId)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalBuildFiles.ps1')
. (Join-Path $PSScriptRoot 'ReleaseFiles.ps1')
$releaseProject = [IO.Path]::GetFullPath($PSScriptRoot)
$releaseRepo = Split-Path $releaseProject -Parent
$releaseBuild = Join-Path $releaseProject 'artifacts\local-mods\BikesharePrototype'
$releaseRoot = Join-Path $releaseProject ('artifacts\release\' + [guid]::NewGuid().ToString('N'))
$releaseStage = Join-Path $releaseRoot 'City Bikes'
$releaseFiles = @(Get-CityBikesRuntimeFiles)
$releaseLicense = Join-Path $releaseRepo 'LICENSE'
$releaseDocs = @('docs\PLAYER_GUIDE.md', 'docs\ARTWORK.md', 'CHANGELOG.md')
if ($StageId) {
    if (-not $Archive -or $StageId -cnotmatch '^[a-f0-9]{32}$') {
        throw 'Use -Archive and the 32-character identifier from a tested release stage.'
    }
    New-CityBikesStagedArchive -ReleaseRoot (Join-Path $releaseProject ('artifacts\release\' + $StageId))
    return
}
$releaseFlavor = Join-Path $releaseBuild 'build-flavor.txt'
if (-not (Test-Path -LiteralPath $releaseFlavor -PathType Leaf) -or
    (Get-Content -LiteralPath $releaseFlavor -Raw).Trim() -cne 'Release-Public') {
    throw 'Release staging requires a successful public Release build.'
}
if ($Archive -and -not (Test-Path -LiteralPath $releaseLicense -PathType Leaf)) {
    throw 'License is pending. Only local staging is available; no distribution archive was created.'
}
# Compile from the exact files recorded in the manifest. Keep the snapshot outside the
# working project so concurrent staging runs and uncommitted edits cannot mix their outputs.
$releaseSource = & git -C $releaseRepo -c core.quotepath=false ls-files --cached --others --exclude-standard
if ($LASTEXITCODE -ne 0) { throw 'Cannot enumerate the release source tree.' }
$snapshot = Join-Path $releaseRepo ('artifacts\release-sources\' + (Split-Path $releaseRoot -Leaf))
$releaseSourceHashes = foreach ($relative in ($releaseSource | Sort-Object -Unique)) {
    $sourceFile = Join-Path $releaseRepo $relative
    if (-not (Test-Path -LiteralPath $sourceFile -PathType Leaf)) { continue }
    $copy = Join-Path $snapshot $relative
    [IO.Directory]::CreateDirectory((Split-Path $copy -Parent)) | Out-Null
    [IO.File]::Copy($sourceFile,$copy)
    [pscustomobject]@{ file = $relative; sha256 = (Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash }
}
$releaseRepo = $snapshot
$releaseLicense = Join-Path $snapshot 'LICENSE'
if ($Archive -and -not (Test-Path -LiteralPath $releaseLicense -PathType Leaf)) { throw 'Snapshot license missing.' }
$project = [xml](Get-Content -LiteralPath (Join-Path $snapshot 'CityBikes\CityBikes.csproj') -Raw)
$publish = ([xml](Get-Content -LiteralPath (Join-Path $snapshot 'CityBikes\Properties\PublishConfiguration.xml') -Raw)).Publish
foreach ($field in 'Version','GameVersion','ShortDescription','DisplayName') {
    $value = $project.SelectSingleNode("/Project/PropertyGroup/$field").InnerText
    $publishedField = if ($field -eq 'Version') { 'ModVersion' } else { $field }
    if (-not $value -or $value -cne $publish.$publishedField.Value) { throw "Release metadata mismatch for $field." }
}
if (-not $publish.LongDescription -or -not $publish.ChangeLog -or -not $publish.Tag.Value) {
    throw 'Missing player description, change log or mod tags.'
}
if ($publish.Thumbnail.Value -cne 'Properties/Thumbnail.png') { throw 'Unexpected listing thumbnail path.' }
$thumbnail = Join-Path $snapshot ('CityBikes/' + $publish.Thumbnail.Value)
Assert-CityBikesThumbnail -Path $thumbnail
& node (Join-Path $snapshot 'check-locales.mjs')
if ($LASTEXITCODE -ne 0) { throw 'Translation checks failed in the release snapshot.' }
$releaseBuild = Join-Path $snapshot 'CityBikes\artifacts\local-mods\BikesharePrototype'
& dotnet build (Join-Path $snapshot 'CityBikes\CityBikes.csproj') -c Release --maxcpucount:1 -p:CityBikesDevelopment=false
if ($LASTEXITCODE -ne 0) { throw 'Release snapshot build failed.' }
if ((Get-Content -LiteralPath (Join-Path $releaseBuild 'build-flavor.txt') -Raw).Trim() -cne 'Release-Public') {
    throw 'Snapshot build did not produce a public Release.'
}
Assert-CityBikesRuntimeFiles -BuildPath $releaseBuild -Files $releaseFiles
foreach ($releaseDoc in $releaseDocs) {
    if (-not (Test-Path -LiteralPath (Join-Path $releaseRepo $releaseDoc) -PathType Leaf)) {
        throw "Required package documentation missing: $releaseDoc"
    }
}
New-Item -ItemType Directory -Path (Join-Path $releaseStage 'Icons') -Force | Out-Null
foreach ($releaseFile in $releaseFiles) {
    Copy-Item -LiteralPath (Join-Path $releaseBuild $releaseFile) -Destination (Join-Path $releaseStage $releaseFile)
}
Set-CityBikesMacInstallName -Path (Join-Path $releaseStage 'BikesharePrototype_mac_x86_64.bundle')
foreach ($releaseDoc in $releaseDocs) {
    Copy-Item -LiteralPath (Join-Path $releaseRepo $releaseDoc) -Destination $releaseStage
}
if (Test-Path -LiteralPath $releaseLicense -PathType Leaf) {
    Copy-Item -LiteralPath $releaseLicense -Destination $releaseStage
}
@"
City Bikes $($publish.ModVersion.Value) - local mod installation

Close Cities: Skylines II and back up your city. Extract the City Bikes folder into
%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods
Keep the DLLs, UI module and Icons folder together. Keep only one installed copy.
Enable City Bikes in your playset and restart the game.
Built for game version $($publish.GameVersion.Value). See PLAYER_GUIDE.md and ARTWORK.md.
Support: https://github.com/mayor-modder/City-Bikes/issues
"@ | Set-Content -LiteralPath (Join-Path $releaseStage 'INSTALL.txt') -Encoding utf8
Assert-CityBikesPortablePackage -Directory $releaseStage
$releaseManifest = Get-ChildItem -LiteralPath $releaseStage -File -Recurse | ForEach-Object {
    [pscustomobject]@{ file = $_.FullName.Substring($releaseStage.Length + 1).Replace('\','/');
        sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash; bytes = $_.Length }
}
$releaseManifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $releaseRoot 'package-manifest.json') -Encoding utf8
$releaseSourceHashes | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $releaseRoot 'source-manifest.json') -Encoding utf8
if ($Archive) {
    New-CityBikesStagedArchive -ReleaseRoot $releaseRoot
} else {
    Write-Output "Staged locally. After checking these exact files, use -Archive -StageId $([IO.Path]::GetFileName($releaseRoot)) to package them without a rebuild."
}
Write-Output "Staged files: $releaseStage"
