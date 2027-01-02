# SPDX-License-Identifier: GPL-3.0-only
param([string]$Output=(Join-Path $PSScriptRoot '../delivery'),[string]$Dotnet='dotnet',[string]$Feed='',[switch]$Beta)
if ($Beta -and !$PSBoundParameters.ContainsKey('Output')) {$Output=Join-Path $PSScriptRoot '../beta'}
$ErrorActionPreference='Stop'
$src=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../src')).Path
$out=[IO.Path]::GetFullPath($Output)
if ($out.StartsWith($src,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path "$out/OpenWTLauncher.exe")){throw 'Use a new output folder outside src'}
if ((Get-ChildItem -LiteralPath $src -Recurse -Force -Attributes ReparsePoint)){throw 'Linked source files are not allowed'}
function Assert-SourceHash([string]$Name,[string]$Expected){
 if ((Get-FileHash -LiteralPath (Join-Path $src $Name)).Hash -ne $Expected){throw "Unexpected input $Name"}
}
if ((Get-ChildItem "$src/scripts" -Directory -Filter 'ai*' | Where-Object { $_.Name -notin 'ai213','ai230' }) -or (Test-Path "$src/trust/versions.json") -or @(Get-ChildItem "$src" -Recurse -File -Filter 'wop.fc*.zip').Count -ne 2){throw 'Unexpected private files'}
Assert-SourceHash 'scripts/vehicle_compat.py' 'ea2eaa0dcd067a492c0053b9a881ff5bbbb1790b51b4e96c25673aeb5c6dcd99'
Assert-SourceHash 'scripts/convert.py' 'aeacc3842f184dc4b762ae7edaaa07f031319b8d7d42410b539e778d4a90b0e1'
Assert-SourceHash 'trust/trial.json' 'cf92f0f3416a83ef254303124a4317973818161c909b167430b38c66736bf6e8'
Assert-SourceHash 'trust/trial.json.sig' '1d5ae84db328a1cd78deeeca0aa12300c2f689860ff3f18d611ec5029dc97e14'
Assert-SourceHash 'trusted-fire/wop.fc.zip' '74cf5b388e58a5cde1ec262d556e5e01f45dff297f88e0b02d9a9759eecf62fb'
Assert-SourceHash 'trusted-fire/wop.fc.adapter.zip' '51bd84b43a98e2586d7ddd74725c3212ab8eac361f2e8c523f427ed4c4c8b215'
Assert-SourceHash 'scripts/ai213/trust.json' '5f467f1b481f63bb0ea12db35d2c3b906130e13bb3258d1f340b80bfe696afe1'
Assert-SourceHash 'trust/r5.pem' '45559d0b5174a53099b388bea947b08901b2539b1f689c5390e34ff3857e3113'
Assert-SourceHash 'scripts/ai230/trust.json' '1c6107bfeadbce9ce8f098fbe47190ff088e399780bd95cc2fcc76f9fd347b59'
if(!$Beta -or @(Get-ChildItem "$src/scripts/ai230" -File).Count -ne 10){throw '0.8.5 beta only'}
foreach($file in (Get-Content "$src/scripts/ai230/trust.json" -Raw|ConvertFrom-Json).files.psobject.Properties){ Assert-SourceHash ("scripts/ai230/"+$file.Name) $file.Value }
$service=Get-Content "$src/scripts/ai213/trust.json" -Raw|ConvertFrom-Json
if (@(Get-ChildItem "$src/scripts/ai213" -File).Count -ne 10){throw 'unexpected service files'}
foreach($file in $service.files.psobject.Properties){ Assert-SourceHash ("scripts/ai213/"+$file.Name) $file.Value }
Assert-SourceHash 'trust/fire.json' '0de6611b3b9c74c4943ca4c95141a3f1b37f1b0c3d838c3b72f44be5519d3283'
Assert-SourceHash 'trust/fire.json.sig' '39b416bdcc62e8dada964824114aff83639c52dea68c3d8eceee761c5551e572'
Assert-SourceHash 'scripts/standalone.py' 'a3a88ad3d70ccbf7a46ae014a067644c185c05287d9b86c838a0dca78aca135f'
Assert-SourceHash 'standalone-base.json' '09c6b142e9c5ef141e1bde92345508dbb11e89d3d9d36350f7fe3185e5ab7685'
Assert-SourceHash 'PatchBaseline.cs' '8511fb3d0c49addcb3b22a3c4e78e0768efdb4259572962ad296919b8e9ff105'
Assert-SourceHash 'trust/original-art.sha256.json' '15230d81d4bb70a8164e51bae4efe545cbd87f83a8bd2dd95b25577f45f93d9a'
Assert-SourceHash 'trusted-fixes/OpenWTFixes.exe' 'de32da37a9d3c58a38e2edf9305b9d7b9833961ef522f039addc52b7448eb4a1'
Assert-SourceHash 'trust/fixes-bridge016.json' 'b0630ecca3957e59b9db246582d704facaf0110284edf0ea432057ddf0a440a1'
Assert-SourceHash 'trust/fixes-bridge015.json' '2648d0797ff00a66fb08494889a691fad37ef9967c896df3b715cd653a6e5fa2'
Assert-SourceHash 'trust/fixes-targets.json' '74c88a132f8a3502add69143cb718b6ae63c139b8cc9c690585ea2b3ff52bb62'
Assert-SourceHash 'trust/fixes-bridge.json' 'dbb21d58b4e66ac1122d83f703468118c0c9dc3cfcd6f91c1440b400b1198eac'
Assert-SourceHash 'Shell.TitleBar.cs' '8badc1bb9e4b5106c47d1f42892b37c95ed928fdbe444ed2859fd9804cab2ae4'
Assert-SourceHash 'trusted-fixes/builtin/fixes-catalog.json' 'afb2c06143320cf0a67f63fb1ae316f30ca4acf16859620c655e05f0345fbd6e'
Assert-SourceHash 'trusted-fixes/builtin/fixes-catalog.json.sig' 'ce5e1ca64f3b6519d1c99dfac741b24039dc6b504dbfecca9706af2789ca827c'
Assert-SourceHash 'trusted-fixes/builtin/groundcrew.fixes.v1_0_2.zip' '3ceb70ecaf319303d3514634179016777a88ab0d96575a8425bdc2d35167eaf3'
Assert-SourceHash 'CreatorKit.zip' '6b082e63e24a373fed14347e58e71b68510d005d102843af223cbfb6e52b3b4f'
if(Test-Path "$src/trusted-hq/hq01.json"){throw 'Unexpected HQ01 index'}
$build=Join-Path (Split-Path -Parent $out) ('.build-'+(Split-Path -Leaf $out))
if(Test-Path $build){throw "Build directory already exists: $build"}
$copy=New-Item -ItemType Directory -Path "$build/src"
foreach($item in Get-ChildItem -LiteralPath $src -Force){
 if($item.Name -notin @('bin','obj','.git')){Copy-Item -LiteralPath $item.FullName -Destination $copy.FullName -Recurse}
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT=1
$env:DOTNET_NOLOGO=1
foreach($n in 'GC_LOCAL_ART','GC_ART_DIR','GC_LOCAL_HTML','LabKey','CustomAfterMicrosoftCommonTargets','DefineConstants'){
 [Environment]::SetEnvironmentVariable($n,$null,'Process')
}
$targets='<Project><Target Name="LogBundle" BeforeTargets="GenerateSingleFileBundle"><WriteLinesToFile File="../bundle-inputs.txt" Lines="@(_FilesToBundle->&apos;%(RelativePath)|%(FullPath)&apos;)" Overwrite="true"/></Target></Project>'
Set-Content "$build/src/Directory.Build.targets" $targets -Encoding utf8NoBOM
$argList=@('publish','WopLauncher.csproj',"-p:GroundBeta=$($Beta.IsPresent.ToString().ToLowerInvariant())",'-c','Release','-r','win-x64','--self-contained','false',
 '-p:PublishSingleFile=true','-p:EnableCompressionInSingleFile=false','-p:IncludeNativeLibrariesForSelfExtract=true',
 '-p:StationIsolated=false','-p:GroundCrewLab=false','-p:CatalogLab=false','-p:UseLocalArt=false',
 '-p:RestoreLockedMode=true','-p:NuGetAudit=false','-p:GroundCrewPublicKey=trust/launcher.pem',
 '-p:GroundCrewSpkiSha256=ffd391e1ba540150af37ac8d978a4a21017c8afb22702b302b609b10c1897acf',
 '-p:CatalogPublicKey=trust/catalog.pem','-p:CatalogSpkiSha256=718c333a968c67763d0a480ef203045b8ca676d2a374673780dd5a82de5660d0',
 '-o',"$build/out")
if($Feed){ $argList+=("-p:RestoreSources="+(Resolve-Path -LiteralPath $Feed).Path) }
Push-Location $copy.FullName
try{
 & $Dotnet @argList
 if($LASTEXITCODE){throw 'Release build failed'}
 $exe="$build/out/WOPLauncher.exe"
 if((Get-Item $exe).VersionInfo.FileVersion -ne '0.8.5.0'){throw 'Wrong version'}
 $expect=if($Beta){'0.8.5-beta'}else{'0.8.5'}
 if((Get-Item $exe).VersionInfo.ProductVersion -ne $expect){throw 'Wrong channel'}
 $page=Get-Content 'ui/generated.html' -Raw
 if($page -match 'data:image/(png|jpeg|avif|webp)|art-local|GC_ART_DIR'){throw 'Unexpected static game art'}
 New-Item -ItemType Directory -Path "$out/notices" |Out-Null
 Copy-Item -LiteralPath $exe -Destination "$out/OpenWTLauncher.exe"
 Copy-Item 'licenses/*.txt' "$out/notices"
 Get-FileHash -LiteralPath "$out/OpenWTLauncher.exe"|Format-List
}finally{Pop-Location}
