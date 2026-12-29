param(
 [Parameter(Mandatory=$true)][string]$BasePackage,
 [Parameter(Mandatory=$true)][string]$NewPackage,
 [string]$QuickLookDir="$env:LOCALAPPDATA\Programs\QuickLook",
 [string]$WorkDir=$PSScriptRoot
)
$ErrorActionPreference='Stop'
$dir=Join-Path $WorkDir ('cycle-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir|Out-Null
$oldTemp=$env:TEMP;$oldTmp=$env:TMP
try{
 $env:TEMP=$env:TMP=$dir
 $framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
 $common="$QuickLookDir\QuickLook.Common.dll"
 Copy-Item -LiteralPath $common -Destination $dir
 $refs=@($common,"$framework\WPF\PresentationCore.dll","$framework\WPF\PresentationFramework.dll","$framework\WPF\WindowsBase.dll","$framework\System.Xaml.dll")|ForEach-Object{"/reference:$_"}
 & "$framework\csc.exe" /nologo /optimize+ /platform:x64 "/out:$dir\PackageLoad.exe" @refs "$PSScriptRoot\PackageLoad.cs"
 if($LASTEXITCODE -ne 0){throw 'Cannot compile'}
 & python "$PSScriptRoot\Cases.py" $dir
 if($LASTEXITCODE -ne 0){throw 'Case failure'}
 Add-Type -AssemblyName System.IO.Compression.FileSystem
 $testPlugin=Join-Path $dir 'QuickLook.Plugin.PureRef'
 New-Item -ItemType Directory -Path $testPlugin |Out-Null
 $names='QuickLook.Plugin.PureRef.dll','QuickLook.Plugin.Metadata.config'
 $inputs=@($BasePackage,$NewPackage,$BasePackage,$NewPackage)
 $versions='1.2.7.0','1.2.8.0','1.2.7.0','1.2.8.0'
 for($i=0;$i -lt 4;$i++){
  $zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $inputs[$i]).Path)
  try{
   if($zip.Entries.Count -ne 2 -or (Compare-Object $names @($zip.Entries.FullName) -CaseSensitive)){throw 'Unexpected package structure'}
   foreach($name in $names){[IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($name),(Join-Path $testPlugin $name),$true)}
  }finally{$zip.Dispose()}
  & "$dir\PackageLoad.exe" $testPlugin $versions[$i] "$dir\cases\thumb-good.pur"
  if($LASTEXITCODE -ne 0){throw "Cannot load $i"}
 }
}finally{$env:TEMP=$oldTemp;$env:TMP=$oldTmp}
