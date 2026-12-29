[CmdletBinding()]
param([string]$QuickLookDir="$env:LOCALAPPDATA\Programs\QuickLook",[string]$Destination)
$ErrorActionPreference='Stop'
$framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$common=Join-Path $QuickLookDir 'QuickLook.Common.dll'
if(!(Test-Path -LiteralPath $common -PathType Leaf)){throw 'Specify the QuickLook installation with -QuickLookDir.'}
$meta=Join-Path $PSScriptRoot 'QuickLook.Plugin.Metadata.config'
$info=([xml](Get-Content -LiteralPath $meta -Raw -Encoding UTF8)).Metadata
$ver=$info.Version
if($ver -notmatch '^\d+\.\d+\.\d+$' -or $info.Namespace -ne 'QuickLook.Plugin.PureRef'){throw 'Invalid release metadata'}
if(!$Destination){$Destination=Join-Path $PSScriptRoot 'artifacts'}
$dir=Join-Path $Destination ("v$ver-"+[Guid]::NewGuid().ToString('N').Substring(0,12))
New-Item -ItemType Directory -Path $dir | Out-Null
$dir=(Resolve-Path -LiteralPath $dir).ProviderPath
$versionFile=Join-Path $dir 'Version.g.cs'
Set-Content -LiteralPath $versionFile -Encoding ASCII -Value @("[assembly: System.Reflection.AssemblyVersion(""$ver.0"")]","[assembly: System.Reflection.AssemblyFileVersion(""$ver.0"")]")
$dll=Join-Path $dir 'QuickLook.Plugin.PureRef.dll'
$compile=@('/nologo','/target:library','/optimize+','/platform:anycpu','/codepage:65001','/warnaserror+',"/out:$dll")
$compile+=@($common,"$framework\WPF\PresentationCore.dll","$framework\WPF\PresentationFramework.dll","$framework\WPF\WindowsBase.dll","$framework\System.Xaml.dll")|ForEach-Object{"/reference:$_"}
$compile+=$versionFile
$resources=Join-Path $dir 'QuickLook.Plugin.PureRef.g.resources'
$writer=[System.Resources.ResourceWriter]::new($resources)
try{
  foreach($name in 'OpenSans-Regular.ttf','OpenSans-Bold.ttf','OpenSans-Light.ttf','LICENSE'){
    $writer.AddResource('fonts/'+$name.ToLowerInvariant(),[IO.File]::OpenRead("$PSScriptRoot\Fonts\$name"),$true)
  }
}finally{$writer.Dispose()}
$compile+="/resource:$resources,QuickLook.Plugin.PureRef.g.resources"
$compile+=Get-ChildItem -LiteralPath "$PSScriptRoot\src" -File -Filter '*.cs' | Sort-Object Name | ForEach-Object {$_.FullName}
& "$framework\csc.exe" @compile
if($LASTEXITCODE -ne 0){throw 'Compilation failed.'}
if([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString() -ne "$ver.0"){throw 'Version mismatch'}
Copy-Item -LiteralPath $meta -Destination $dir
Add-Type -AssemblyName System.IO.Compression.FileSystem
$package=Join-Path $dir "QuickLook.Plugin.PureRef.v$ver.qlplugin"
$zip=[IO.Compression.ZipFile]::Open($package,[IO.Compression.ZipArchiveMode]::Create)
try{
 foreach($name in 'QuickLook.Plugin.PureRef.dll','QuickLook.Plugin.Metadata.config'){
   [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $dir $name),$name) | Out-Null
 }
}finally{$zip.Dispose()}
[pscustomobject]@{Directory=$dir;Dll=$dll;Package=$package;Version=$ver;SHA256=(Get-FileHash -LiteralPath $package).Hash}
