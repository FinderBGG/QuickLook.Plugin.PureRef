param([Parameter(Mandatory)][string]$Package,[Parameter(Mandatory)][string]$SamplePath,[Parameter(Mandatory)][string]$WorkDir,[string]$Cases,[int]$Rounds=5,[switch]$LongIdle,[string]$QuickLookDir="$env:LOCALAPPDATA\Programs\QuickLook")
$ErrorActionPreference='Stop'
$run=Join-Path $WorkDir ('switch-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run|Out-Null
$run=(Resolve-Path -LiteralPath $run).ProviderPath
$old1=$env:TMP;$old2=$env:TEMP
try{
 $env:TMP=$env:TEMP=$run
 if(!$Cases){
   $Cases="$run\cases"
   & python "$PSScriptRoot\SwitchCases.py" $Cases
   if($LASTEXITCODE){throw 'Switch board creation failed'}
 }
 $framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
 $common="$QuickLookDir\QuickLook.Common.dll"
 Copy-Item -LiteralPath $common -Destination $run
 $refs=@($common,"$framework\WPF\PresentationCore.dll","$framework\WPF\PresentationFramework.dll","$framework\WPF\WindowsBase.dll","$framework\System.Xaml.dll")|ForEach-Object{"/reference:$_"}
 & "$framework\csc.exe" /nologo /optimize+ /platform:x64 /codepage:65001 "/out:$run\SwitchBench.exe" @refs "$PSScriptRoot\SwitchBench.cs"
 if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
 $dll="$run\QuickLook.Plugin.PureRef.dll"
 Add-Type -AssemblyName System.IO.Compression.FileSystem
 $zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Package).Path)
 try{[IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('QuickLook.Plugin.PureRef.dll'),$dll)}finally{$zip.Dispose()}
 if([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString() -notin '1.2.7.0','1.2.8.0'){throw 'wrong DLL'}
 $csv="$run\switch.csv"
 $csv
 & "$run\SwitchBench.exe" $dll $SamplePath $Cases $Rounds ([int]$LongIdle.IsPresent) | Set-Content -LiteralPath $csv -Encoding ascii
 if($LASTEXITCODE){throw 'Switch test failed'}
}finally{$env:TMP=$old1;$env:TEMP=$old2}
