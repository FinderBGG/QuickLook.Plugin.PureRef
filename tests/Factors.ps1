param(
 [Parameter(Mandatory)][string]$BasePackage,
 [Parameter(Mandatory)][string]$Package,
 [Parameter(Mandatory)][string]$SamplePath,
 [Parameter(Mandatory)][string]$WorkDir,
 [int]$Rounds=4,
 [string]$QuickLookDir="$env:LOCALAPPDATA\Programs\QuickLook"
)
$ErrorActionPreference='Stop'
$dir=Join-Path $WorkDir ('factors-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir | Out-Null
$dir=(Resolve-Path -LiteralPath $dir).ProviderPath
$t=$env:TEMP;$t2=$env:TMP
try{
 $env:TEMP=$env:TMP=$dir
 $framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
 $common="$QuickLookDir\QuickLook.Common.dll"
 Add-Type -AssemblyName System.IO.Compression.FileSystem
 $list=$BasePackage,$Package
 foreach($id in 0,1){
  $sub=Join-Path $dir "$id"
  New-Item -ItemType Directory -Path $sub | Out-Null
  Copy-Item -LiteralPath $common -Destination $sub
  $dll="$sub\QuickLook.Plugin.PureRef.dll"
  $zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $list[$id]).Path)
  try{[IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('QuickLook.Plugin.PureRef.dll'),$dll)}finally{$zip.Dispose()}
  if([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString() -ne "1.2.$($id+4).0"){throw 'wrong DLL'}
  $refs=@($common,$dll,"$framework\WPF\PresentationCore.dll","$framework\WPF\PresentationFramework.dll","$framework\WPF\WindowsBase.dll","$framework\System.Xaml.dll")|ForEach-Object{"/reference:$_"}
  & "$framework\csc.exe" /nologo /optimize+ /platform:x64 /codepage:65001 "/out:$sub\QuickLookPureRef.Tests.exe" @refs "$PSScriptRoot\Factors.cs"
  if($LASTEXITCODE){throw 'Compilation failed'}
 }
 $before=(Get-FileHash -LiteralPath $SamplePath).Hash
 $csv="$dir\factors.csv"
 'round,version,workers,store,load_ms,peak_mib,working_mib,private_mib,setup_ms,decode_ms,temp_bytes,images'|Set-Content -LiteralPath $csv -Encoding ascii
 $csv
 foreach($i in 1..$Rounds){
  $order='0 3 disk','0 3 map','0 8 disk','0 8 map','1 8 map','1 10 map'
  if($i%2 -eq 0){[array]::Reverse($order)}
  foreach($cell in $order){
    $id,$workers,$store=$cell.Split(' ')
    & "$dir\$id\QuickLookPureRef.Tests.exe" $SamplePath $i $workers $store | Add-Content -LiteralPath $csv -Encoding ascii
    if($LASTEXITCODE){throw "Failed $cell"}
  }
  Write-Output "Round $i"
 }
 if((Get-FileHash -LiteralPath $SamplePath).Hash -ne $before){throw 'Board changed'}
}finally{$env:TEMP=$t;$env:TMP=$t2}
