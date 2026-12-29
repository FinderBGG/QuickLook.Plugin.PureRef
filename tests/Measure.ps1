param(
 [Parameter(Mandatory)][string]$Package,
 [Parameter(Mandatory)][string]$BasePackage,
 [Parameter(Mandatory)][string]$SamplePath,
 [Parameter(Mandatory)][string]$WorkDir,
 [int]$Pairs=6,[int]$Opens=4,
 [string]$QuickLookDir="$env:LOCALAPPDATA\Programs\QuickLook"
)
$ErrorActionPreference='Stop'
$dir=Join-Path $WorkDir ('measure-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir|Out-Null
$dir=(Resolve-Path -LiteralPath $dir).ProviderPath
$orig=$env:TEMP;$orig2=$env:TMP
try{
 $env:TEMP=$env:TMP=$dir
 $framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
 Copy-Item -LiteralPath "$QuickLookDir\QuickLook.Common.dll" -Destination $dir
 $refs=@("$framework\WPF\PresentationCore.dll","$framework\WPF\PresentationFramework.dll","$framework\WPF\WindowsBase.dll","$framework\System.Xaml.dll")|ForEach-Object{"/reference:$_"}
 & "$framework\csc.exe" /nologo /optimize+ /platform:x64 /codepage:65001 "/out:$dir\Bench.exe" @refs "$PSScriptRoot\Benchmark.cs"
 if($LASTEXITCODE -ne 0){throw 'Benchmark compilation failed'}
 Add-Type -AssemblyName System.IO.Compression.FileSystem
 $files=@($BasePackage,$Package)
 foreach($i in 0,1){
    $z=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $files[$i]).Path)
    try{
        [IO.Compression.ZipFileExtensions]::ExtractToFile($z.GetEntry('QuickLook.Plugin.PureRef.dll'),"$dir\$i.dll")
    }finally{$z.Dispose()}
    if([Reflection.AssemblyName]::GetAssemblyName("$dir\$i.dll").Version.ToString() -ne @('1.2.7.0','1.2.8.0')[$i]){throw 'wrong builds'}
 }
 if((Get-FileHash -LiteralPath "$dir\0.dll").Hash -ne 'B2E59B92A6994F799C5EF0A7B881A436EA89474263E3BD19180B10C383460726'){throw 'Require original 1.2.7.'}
 $before=(Get-FileHash -LiteralPath $SamplePath).Hash
 $csv="$dir\timing.csv"
 'pair,version,open,thumb_ms,full_ms,cpu_ms,private_mib,peak_ws_mib,ready_ws_mib,queue_ms,snapshot_ms,model_ms,decode_ms,draw_ms,temp_bytes,text_ms,reused,header_queue_ms,header_ms,thumb_decode_ms,lookup_ms,ready_at_ms,handoff_at_ms,first_render_at_ms,text_precise_ms,text_join_ms,text_parallel,clip_ms,paint_check_ms,group_ms,freeze_ms,rect_clips,exact_clips' |Set-Content -LiteralPath $csv -Encoding ascii
 Write-Output $csv
 for($n=1;$n -le $Pairs;$n++){
    $order=if($n%2 -eq 1){0,1}else{1,0}
    foreach($i in $order){
       $result=& "$dir\Bench.exe" "$dir\$i.dll" $SamplePath $n $Opens
       if($LASTEXITCODE -ne 0 -or $result.Count -ne $Opens){throw "benchmark failed $i, $n"}
       $result|Add-Content -LiteralPath $csv -Encoding ascii
       Write-Output "$n of $Pairs, $i"
    }
 }
 if((Get-FileHash -LiteralPath $SamplePath).Hash -ne $before){throw 'Source changed'}
}finally{$env:TEMP=$orig;$env:TMP=$orig2}
