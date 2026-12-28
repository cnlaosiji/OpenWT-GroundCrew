# PowerShell 7, .NET 10, node. Run from the repository. Offline fixtures only.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[string]$Dotnet="dotnet")
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($Output)
if(Test-Path $root){throw 'Use a new empty test path'}
New-Item -ItemType Directory "$root\mock","$root\test-profile" | Out-Null
$key=[Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
$pem="$root\public.pem"
[IO.File]::WriteAllText($pem,$key.ExportSubjectPublicKeyInfoPem())
$exe="$root\OpenWTLauncher.exe"
$mock="$root\mock"
$owner="https://github.com/cnlaosiji/OpenWT-GroundCrew"
New-Item -ItemType File "$mock\isolated.fixture"|Out-Null
$profile="$root\test-profile"
'{"folder":"isolated","source":"offline","checkMods":false}'|Set-Content "$profile\settings.json"
'{"channel":"stable","auto":true}'|Set-Content "$profile\groundcrew.json"
$prev=(Get-FileHash "$profile\settings.json","$profile\groundcrew.json").Hash -join ":"
$checks=[Collections.Generic.List[string]]::new()
function Assert-CrewCheck([bool]$Ok,[string]$Label) {
 if(!$Ok){throw $Label}
 $checks.Add($Label);Write-Host "OK $Label"
}
function Write-CrewSigned([string]$Text,[string]$Path) {
 $raw=[Text.Encoding]::UTF8.GetBytes($Text)
 $sig=$key.SignData($raw,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
 [IO.File]::WriteAllBytes($Path,$raw)
 [IO.File]::WriteAllText("$Path.sig",[Convert]::ToBase64String($sig))
}
function New-CrewFixture([string]$Version,[string]$Channel){
 $name=if($Channel -eq 'stable'){'latest'}else{'beta'}
 $tag=if($Channel -eq 'stable'){"v$Version"}else{"beta-v$Version"}
 $asset="$mock\OpenWTLauncher.exe"
 Copy-Item "$root\$Version\WOPLauncher.exe" $asset -Force
 $item=[ordered]@{schema=1;product="OpenWT-GroundCrew";channel=$Channel;version=$Version;url="$owner/releases/download/$tag/OpenWTLauncher.exe";size=(Get-Item $asset).Length;sha256=(Get-FileHash $asset).Hash.ToLowerInvariant();notes="隔离联调版本 $Version · 仅用于测试。更新后将检查地勤站界面，并保留本地设置。"}
 Write-CrewSigned ($item|ConvertTo-Json -Compress) "$mock\$name.json"
}
function Invoke-CrewCycle([string]$Version,[string]$Expected){
 $old=(Get-FileHash $exe).Hash
 $p=Start-Process -FilePath $exe -ArgumentList '--lab-cycle' -WorkingDirectory $root -WindowStyle Hidden -PassThru
 if(!$p.WaitForExit(60000) -or $p.ExitCode -ne 0){throw (Get-Content "$mock\error.txt" -Raw)}
 $status="$profile\groundcrew-result.json"
 $limit=(Get-Date).AddSeconds(90)
 do{
   Start-Sleep -Milliseconds 300
   if(Test-Path $status){$r=Get-Content $status -Raw|ConvertFrom-Json}
 }until($r.target -eq $Version -or (Get-Date) -gt $limit)
 if($r.target -ne $Version -or $r.outcome -ne $Expected){throw ($r|ConvertTo-Json)}
 Assert-CrewCheck ($r.outcome -eq $Expected) "$Version $Expected"
 $new=if($Expected -eq 'installed'){(Get-FileHash "$mock\OpenWTLauncher.exe").Hash}else{$old}
 Assert-CrewCheck ((Get-FileHash $exe).Hash -eq $new) "$Version executable hash"
 Assert-CrewCheck ((Get-FileHash "$root\$($r.backup)\OpenWTLauncher.exe").Hash -eq $old) "$Version backup hash"
 Assert-CrewCheck (((Get-FileHash "$profile\settings.json","$profile\groundcrew.json").Hash -join ':') -eq $prev) "$Version settings preserved"
 $t=Get-Content "$mock\transfer.json" -Raw|ConvertFrom-Json
 Assert-CrewCheck ($t.paused -gt 0 -and $t.paused -eq $t.resumed) "$Version pause + offline retry + resume"
 Copy-Item "$mock\transfer.json" "$root\$Version-transfer.json"
 Copy-Item $status "$root\$Version-result.json"
}
try{
 foreach($v in '0.4.0','0.4.1','0.4.2'){
  & $Dotnet publish WopLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true --no-restore -p:GroundCrewLab=true "-p:LabKey=$pem" "-p:Version=$v" -o "$root\$v" -v quiet
  if($LASTEXITCODE){throw 'Build failed'}
  Write-Host "Built $v"
 }
 Copy-Item "$root\0.4.0\WOPLauncher.exe" $exe
 New-CrewFixture '0.4.1' 'stable'
 Invoke-CrewCycle '0.4.1' 'installed'
 New-Item -ItemType File "$root\lab-fail-health"|Out-Null
 New-CrewFixture '0.4.2' 'beta'
 Invoke-CrewCycle '0.4.2' 'restored'
 & $Dotnet build tools/Verify/Verify.csproj -c Release --no-restore -v quiet
 if($LASTEXITCODE){throw 'Verifier build failed'}
 $verify='tools/Verify/bin/Release/net10.0/GroundCrewVerify.dll'
 function Test-CrewContract([string]$Label,[string]$Json,[bool]$Pass=$false,[string]$Channel='beta',[string]$Current='0.4.1',[string]$File="$mock\OpenWTLauncher.exe",[switch]$Tamper){
   $j="$root\negative.json"
   Write-CrewSigned $Json $j
   if($Tamper){[IO.File]::AppendAllText($j,' ')}
   $log=& $Dotnet $verify $pem $j "$j.sig" $File $Channel $Current 2>&1
   Assert-CrewCheck (($LASTEXITCODE -eq 0) -eq $Pass) $Label
   "$Label  $log"|Add-Content "$root\contract.log"
 }
 $json=[IO.File]::ReadAllText("$mock\beta.json")
 Test-CrewContract 'valid beta' $json $true
 Test-CrewContract 'tampered raw bytes' $json -Tamper
 Test-CrewContract 'wrong channel' $json -Channel 'stable'
 Test-CrewContract 'same version' $json -Current '0.4.2'
 Test-CrewContract 'downgrade' $json -Current '0.5.0'
 Test-CrewContract 'wrong PE version' $json.Replace('0.4.2','0.4.3')
 Test-CrewContract 'untrusted origin' $json.Replace('github.com','github.com.invalid')
 Test-CrewContract 'wrong tag' $json.Replace('beta-v','v')
 Test-CrewContract 'wrong product' $json.Replace('OpenWT-GroundCrew','Different')
 Test-CrewContract 'wrong attachment' $json -File $exe
 Test-CrewContract 'size cap' ($json -replace '"size":\d+','"size":536870912')
 Test-CrewContract 'wrong hash' ($json -replace '"sha256":"[a-f0-9]+"',('"sha256":"' + ('0'*64)+'"'))
 Test-CrewContract 'duplicate property' $json.Replace('"schema":1','"schema":1,"schema":1')
 Test-CrewContract 'stable' ([IO.File]::ReadAllText("$mock\latest.json")) $true 'stable' '0.4.0' $exe
 $p=Start-Process -FilePath $exe -ArgumentList '--gc-swap' -WorkingDirectory $root -WindowStyle Hidden -PassThru
 Assert-CrewCheck ($p.WaitForExit(12000) -and $p.ExitCode -eq 3) 'unsolicited swap refused'
 $checks|ConvertTo-Json|Set-Content "$root\passed.json"
}finally{$key.Dispose()}
