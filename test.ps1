[CmdletBinding()]
param(
 [string]$QuickLookDir="$env:LOCALAPPDATA\Programs\QuickLook",
 [string]$Package,
 [string]$WorkDir,
 [string]$SamplePath,
 [string]$PythonPath='python',
 [string]$BaselinePackage,
 [string]$RoundTripDir,
 [string]$LegacySample,
 [switch]$LargeScene,
 [string[]]$Suites
)
$ErrorActionPreference='Stop'
if(!$WorkDir){$WorkDir=Join-Path $PSScriptRoot 'verification'}
$test=Join-Path $WorkDir ('run-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $test|Out-Null
$test=(Resolve-Path -LiteralPath $test).ProviderPath
$framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$common=Join-Path $QuickLookDir 'QuickLook.Common.dll'
$oldTmp=$env:TMP;$oldTemp=$env:TEMP
try {
 $env:TMP=$env:TEMP=Join-Path $test 'tmp'
 New-Item -ItemType Directory -Path $env:TEMP |Out-Null
 if(!$Package){$Package=(& "$PSScriptRoot\build.ps1" -QuickLookDir $QuickLookDir -Destination "$test\build").Package}
 $Package=(Resolve-Path -LiteralPath $Package).ProviderPath
 if($SamplePath){$SamplePath=(Resolve-Path -LiteralPath $SamplePath).ProviderPath}
 $sampleHash=if($SamplePath){(Get-FileHash -LiteralPath $SamplePath).Hash}
 Write-Output "Package SHA256 $((Get-FileHash -LiteralPath $Package).Hash)"
 Write-Output "Work $test"
 Add-Type -AssemblyName System.IO.Compression.FileSystem
 $archive=[IO.Compression.ZipFile]::OpenRead($Package)
 $expected=@('QuickLook.Plugin.Metadata.config','QuickLook.Plugin.PureRef.dll')
 try {
   if($archive.Entries.Count -ne 2 -or (Compare-Object $expected @($archive.Entries.FullName) -CaseSensitive)){throw 'Unexpected package files'}
   foreach($name in $expected){
     [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry($name),(Join-Path $test $name))
   }
 }finally{$archive.Dispose()}
 $dll=Join-Path $test $expected[1]
 $meta=Join-Path $test $expected[0]
 $version=([xml](Get-Content -LiteralPath $meta -Encoding UTF8 -Raw)).Metadata.Version
 if([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString() -ne "$version.0" -or (Get-FileHash -LiteralPath $meta).Hash -ne (Get-FileHash -LiteralPath "$PSScriptRoot\QuickLook.Plugin.Metadata.config").Hash){throw 'Metadata does not match'}
 Write-Output "PASS assembly + manifest $version"
 & $PythonPath "$PSScriptRoot\tests\Cases.py" $test
 if($LASTEXITCODE -ne 0){throw 'Synthetic scene generation failed'}
 $cases=Join-Path $test 'cases'
 & $PythonPath "$PSScriptRoot\tests\Extended.py" "$cases\extended.pur"
 if($LASTEXITCODE -ne 0){throw 'Extended generation failed'}
 & $PythonPath "$PSScriptRoot\tests\Ordering.py" $cases
 if($LASTEXITCODE -ne 0){throw 'Ordering case generation failed'}
 & $PythonPath "$PSScriptRoot\tests\Canvas.py" $cases
 if($LASTEXITCODE -ne 0){throw 'Canvas case generation failed'}
 & $PythonPath "$PSScriptRoot\tests\SwitchCases.py" $cases
 if($LASTEXITCODE -ne 0){throw 'Mixed board generation failed'}
 foreach($key in 'compare','groups'){
   & $PythonPath "$PSScriptRoot\tests\NativeCases.py" $cases "$cases\$key.pur"
   if($LASTEXITCODE -ne 0){throw 'Native fixture generation failed'}
 }
 $opts=@()
 if($LargeScene){$opts+='--large'}
 & $PythonPath "$PSScriptRoot\tests\AuditCases.py" $cases @opts
 if($LASTEXITCODE -ne 0){throw 'Audit fixture generation failed'}
 & $PythonPath "$PSScriptRoot\tests\SaveCases.py" "$PSScriptRoot\tests" $cases "$cases\checks"
 if($LASTEXITCODE -ne 0){throw 'Save/clipboard fixture generation failed'}
 & $PythonPath "$PSScriptRoot\tests\StabilityCases.py" $cases
 if($LASTEXITCODE -ne 0){throw 'Stability fixture generation failed'}
 & $PythonPath "$PSScriptRoot\tests\FollowUpCases.py" $cases
 if($LASTEXITCODE -ne 0){throw 'Follow-up fixture generation failed'}
 Write-Output "Maintenance scenes $(@(Get-ChildItem -LiteralPath "$cases\checks" -File -Filter '*.pur').Count)"
 if($RoundTripDir){
   foreach($name in 'empty21-saved','ties-saved','ties-group-saved','converted','converted26','converted34'){
     Copy-Item -LiteralPath (Join-Path $RoundTripDir "$name.pur") -Destination $cases
   }
 }
 if($LegacySample){Copy-Item -LiteralPath $LegacySample -Destination "$cases\legacy.pur"}
 Write-Output "Test scene count $(@(Get-ChildItem -LiteralPath $cases -File -Filter '*.pur').Count)"
 if($BaselinePackage){
   $archive=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $BaselinePackage).Path)
   $original=Join-Path $test 'original.dll'
   try { [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('QuickLook.Plugin.PureRef.dll'),$original) }
   finally { $archive.Dispose() }
   if((Get-FileHash -LiteralPath $original).Hash -ne 'B2E59B92A6994F799C5EF0A7B881A436EA89474263E3BD19180B10C383460726'){throw 'Need the archived 1.2.7 package'}
 }
 if(!$Suites){
   $Suites=@('ExtendedTests','BranchTests','CanvasTests','Regression','HostTests','DetailTests','MemoryTests','ClassicTests','AuditTests','MaintenanceTests','FollowUpTests','LocalizationTests')
   if($BaselinePackage){$Suites+=@('ParityTests')}
   if($SamplePath){$Suites+=@('SmokeTests','UiTests','ZoomTests')}
 }
 $refs=@($common,$dll,"$framework\WPF\PresentationCore.dll","$framework\WPF\PresentationFramework.dll","$framework\WPF\WindowsBase.dll","$framework\System.Xaml.dll")|ForEach-Object{"/reference:$_"}
 foreach($suite in $Suites){
   if($suite -notin @('SmokeTests','UiTests','ExtendedTests','BranchTests','CanvasTests','Regression','HostTests','DetailTests','MemoryTests','ClassicTests','AuditTests','MaintenanceTests','FollowUpTests','LocalizationTests','ParityTests','ZoomTests')){throw 'Unknown suite'}
   $suiteDir=Join-Path $test $suite
   New-Item -ItemType Directory -Path $suiteDir|Out-Null
   Copy-Item -LiteralPath $dll,$common -Destination $suiteDir
   $exe=Join-Path $suiteDir 'QuickLookPureRef.Tests.exe'
   $compile=@('/nologo','/codepage:65001','/platform:x64','/optimize+',"/out:$exe")+$refs+@("$PSScriptRoot\tests\$suite.cs")
   & "$framework\csc.exe" @compile
   if($LASTEXITCODE -ne 0){throw "Compile failure $suite"}
   $testArgs=@($cases)
   if($suite -eq 'ZoomTests'){$testArgs=@($SamplePath)}
   if($suite -eq 'ParityTests'){
     if(!$BaselinePackage){throw 'Specify -BaselinePackage for comparison'}
     $testArgs+=@($original)
   }
   if($suite -in 'DetailTests','ParityTests' -and $SamplePath){$testArgs+=@($SamplePath)}
   if($suite -eq 'HostTests' -and $SamplePath){$testArgs+=@($SamplePath)}
   if($suite -eq 'SmokeTests'){$testArgs=@($SamplePath,"$suiteDir\board.png","$cases\fixture.pur")}
   if($suite -eq 'UiTests'){$testArgs=@($SamplePath,"$suiteDir\ui.png","$cases\fallback.pur","$cases\corrupt.pur")}
   if($suite -eq 'ExtendedTests'){$testArgs=@("$cases\extended.pur","$test\extended.png")}
   Write-Output "Suite $suite"
   & $exe @testArgs | Tee-Object -FilePath "$test\$suite.log"
   if($LASTEXITCODE -ne 0){throw "Failed $suite"}
 }
 if($SamplePath -and (Get-FileHash -LiteralPath $SamplePath).Hash -ne $sampleHash){throw 'Sample changed'}
 if(Get-ChildItem -LiteralPath $env:TEMP -File -Recurse -Filter 'scene.db'){throw 'Leaked snapshot'}
 Write-Output "PASS isolated package test complete"
} finally { $env:TMP=$oldTmp; $env:TEMP=$oldTemp }
