[CmdletBinding()]
param(
 [Parameter(Mandatory)][string]$Package,
 [Parameter(Mandatory)][string]$Cases,
 [Parameter(Mandatory)][string]$WorkDir,
 [string]$QuickLookDir="$env:LOCALAPPDATA\Programs\QuickLook",
 [string]$BasePackage,
 [switch]$Visible
)
$ErrorActionPreference='Stop'
$dir=Join-Path $WorkDir ('viewer-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir | Out-Null
$dir=(Resolve-Path -LiteralPath $dir).ProviderPath
$Cases=(Resolve-Path -LiteralPath $Cases).ProviderPath
$runtime="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$plug=Join-Path $dir 'UserData\QuickLook.Plugin\QuickLook.Plugin.PureRef'
New-Item -ItemType Directory -Path $plug,"$dir\tmp" | Out-Null
Get-ChildItem -LiteralPath $QuickLookDir -File | Where-Object { $_.Extension -eq '.dll' -or $_.Name -in @('QuickLook.exe','QuickLook.exe.config') } | Copy-Item -Destination $dir
Copy-Item -LiteralPath "$dir\QuickLook.exe.config" -Destination "$dir\HostCheck.exe.config"
New-Item -ItemType File -Path "$dir\portable.lock" | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$Package=(Resolve-Path -LiteralPath $Package).ProviderPath
if($BasePackage){
 $BasePackage=(Resolve-Path -LiteralPath $BasePackage).ProviderPath
 $folder='QuickLook.Plugin\QuickLook.Plugin.PluginInstaller'
 New-Item -ItemType Directory -Path "$dir\$folder"|Out-Null
 Copy-Item -LiteralPath "$QuickLookDir\$folder\QuickLook.Plugin.PluginInstaller.dll","$QuickLookDir\$folder\System.IO.Compression.dll" -Destination "$dir\$folder"
}
foreach($pkg in @($Package,$BasePackage)){
 if(!$pkg){continue}
 $zip=[IO.Compression.ZipFile]::OpenRead($pkg)
 try{
  $names='QuickLook.Plugin.Metadata.config','QuickLook.Plugin.PureRef.dll'
  if($zip.Entries.Count -ne 2 -or (Compare-Object $names @($zip.Entries.FullName) -CaseSensitive)){throw 'Unexpected package contents'}
  $reader=[IO.StreamReader]::new($zip.GetEntry($names[0]).Open())
  try{if(([xml]$reader.ReadToEnd()).Metadata.Namespace -cne 'QuickLook.Plugin.PureRef'){throw 'Wrong plugin namespace'}}finally{$reader.Dispose()}
  if(!$BasePackage){foreach($name in $names){[IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($name),(Join-Path $plug $name))}}
 }finally{$zip.Dispose()}
}
$refs=@("$dir\QuickLook.Common.dll","$runtime\WPF\PresentationCore.dll","$runtime\WPF\PresentationFramework.dll","$runtime\WPF\WindowsBase.dll","$runtime\System.Xaml.dll","$runtime\System.Windows.Forms.dll","$runtime\System.Drawing.dll") | ForEach-Object {"/reference:$_"}
& "$runtime\csc.exe" /nologo /codepage:65001 /platform:x64 "/out:$dir\HostCheck.exe" "/win32manifest:$PSScriptRoot\HostWindow.manifest" @refs "$PSScriptRoot\HostWindow.cs"
if ($LASTEXITCODE){throw 'Compile error'}
$oldT=$env:TEMP;$oldTmp=$env:TMP
$mode=if($Visible){'visible'}else{'hidden'}
Push-Location -LiteralPath $dir
try{
 $env:TEMP=$env:TMP="$dir\tmp"
 if($BasePackage){
   foreach($pkg in @($BasePackage,$Package,$BasePackage,$Package)){
     $version=if($pkg -eq $Package){'1.2.8.0'}else{'1.2.7.0'}
     & "$dir\HostCheck.exe" $Cases install $pkg $version
     if($LASTEXITCODE){throw 'QuickLook installer failed'}
     $zip=[IO.Compression.ZipFile]::OpenRead($pkg)
     try{
       foreach($name in $names){
         $stream=$zip.GetEntry($name).Open()
         try{if((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath "$plug\$name").Hash){throw 'Installer payload mismatch'}}finally{$stream.Dispose()}
       }
     }finally{$zip.Dispose()}
   }
 }
 & "$dir\HostCheck.exe" $Cases $mode
 if($LASTEXITCODE){throw 'ViewerWindow check failed'}
}finally{Pop-Location;$env:TEMP=$oldT;$env:TMP=$oldTmp}
