[CmdletBinding()]
param(
    [string]$Tag,
    [string]$QuickLookDir,
    [string]$Destination = (Join-Path $PSScriptRoot '../artifacts'),
    [string]$PythonPath = 'python'
)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content -LiteralPath "$project/QuickLook.Plugin.Metadata.config" -Raw -Encoding utf8)).Metadata.Version
if ($version -notmatch '^\d+\.\d+\.\d+$' -or ($Tag -and $Tag -cne "v$version")) {
    throw "Release tag $Tag does not match v$version"
}
$work = Join-Path $Destination ('build-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$work = (Resolve-Path -LiteralPath $work).ProviderPath
if (!$QuickLookDir) {
    # Use the official portable release only as a compile-time reference.
    $QuickLookDir = Join-Path $work 'reference'
    New-Item -ItemType Directory -Path $QuickLookDir | Out-Null
    $archive = Join-Path $work 'QuickLook-4.5.0.zip'
    $expected = '852d8bcccd984e416fc8491ccedb848f0c3472e930ee0d292188b2ea3df524e0'
    $url = 'https://github.com/QL-Win/QuickLook/releases/download/4.5.0/QuickLook-4.5.0.zip'
    & curl.exe --fail --location --silent --show-error --retry 3 --max-time 300 --output $archive $url
    if ($LASTEXITCODE -or (Get-FileHash -LiteralPath $archive).Hash -ne $expected) {
        throw 'Could not verify the upstream QuickLook 4.5.0 archive.'
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $common = @($zip.Entries | Where-Object Name -eq 'QuickLook.Common.dll')
        if ($common.Count -ne 1) { throw 'Expected one QuickLook.Common.dll in the upstream archive.' }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($common[0], "$QuickLookDir/QuickLook.Common.dll")
    } finally { $zip.Dispose() }
}
$built = & "$project/build.ps1" -QuickLookDir $QuickLookDir -Destination $work
if ($built.Version -ne $version -or !$built.Package) { throw 'The compiled package has the wrong version.' }
# These suites use synthetic scenes and an in-memory copy receiver.
& "$project/test.ps1" -QuickLookDir $QuickLookDir -Package $built.Package -WorkDir "$work/checks" -PythonPath $PythonPath -Suites @('ExtendedTests','BranchTests','ClassicTests','LocalizationTests')
$dist = Join-Path $Destination 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$name = 'QuickLook.Plugin.PureRef.qlplugin'
Copy-Item -LiteralPath $built.Package -Destination "$dist/$name" -Force
$checksum = (Get-FileHash -LiteralPath "$dist/$name").Hash.ToLowerInvariant()
if ($checksum -ne $built.SHA256) { throw 'The tested package changed during staging.' }
[IO.File]::WriteAllText("$dist/SHA256.txt", "$checksum  $name"+[char]10, [Text.Encoding]::ASCII)
Write-Output "Verified QuickLook.Plugin.PureRef v$version ($checksum)"
