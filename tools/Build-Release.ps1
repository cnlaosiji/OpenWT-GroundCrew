# SPDX-License-Identifier: GPL-3.0-only
param([string]$Output=(Join-Path $PSScriptRoot '../delivery'),[string]$Dotnet='dotnet',[string]$Feed='')
$ErrorActionPreference='Stop'
$src=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../src')).Path
$out=[IO.Path]::GetFullPath($Output)
if ($out.StartsWith($src,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path "$out/OpenWTLauncher.exe")){throw 'Use a new output folder outside src'}
if ((Get-ChildItem -LiteralPath $src -Recurse -Force -Attributes ReparsePoint)){throw 'Linked source files are not allowed'}
function Assert-SourceHash([string]$Name,[string]$Expected){
 if ((Get-FileHash -LiteralPath (Join-Path $src $Name)).Hash -ne $Expected){throw "Unexpected input $Name"}
}
if ((Get-ChildItem "$src/scripts" -Directory -Filter 'ai*') -or (Test-Path "$src/trust/versions.json") -or (Get-ChildItem "$src" -Recurse -File -Filter 'wop.fc*.zip')){throw 'Unexpected private files'}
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
Assert-SourceHash 'CreatorKit.zip' '06df0a5361af9a0a5990d84367fd61078f6714c810384f7471d04f3ca7b3787b'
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
$argList=@('publish','WopLauncher.csproj','-c','Release','-r','win-x64','--self-contained','false',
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
 if((Get-Item $exe).VersionInfo.FileVersion -ne '0.7.2.0'){throw 'Wrong version'}
 $page=Get-Content 'ui/generated.html' -Raw
 if($page -match 'data:image/(png|jpeg|avif|webp)|art-local|GC_ART_DIR'){throw 'Unexpected static game art'}
 New-Item -ItemType Directory -Path "$out/notices" |Out-Null
 Copy-Item -LiteralPath $exe -Destination "$out/OpenWTLauncher.exe"
 Copy-Item 'licenses/*.txt' "$out/notices"
 Get-FileHash -LiteralPath "$out/OpenWTLauncher.exe"|Format-List
}finally{Pop-Location}
