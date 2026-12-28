#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('0.9.5','0.9.5+')][string]$BaseVersion,
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$Updated,
    [Parameter(Mandatory)][string[]]$Files,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$From,
    [string]$Notes=''
)
$ErrorActionPreference='Stop'
function Resolve-PatchInput([string]$Root,[string]$Relative){
    $current=(Resolve-Path -LiteralPath $Root).Path
    foreach($segment in $Relative.Split('/')){
        if(!$segment -or $segment -in '.','..' -or $segment -match '[:\\~]' -or $segment.EndsWith('.') -or $segment.Trim() -ne $segment){throw "Invalid path $Relative"}
        $current=Join-Path $current $segment
        if((Test-Path -LiteralPath $current) -and ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Unexpected link $Relative"}
    }
    return $current
}
function Get-PatchDigest([string]$Path){
    if(Test-Path -LiteralPath $Path -PathType Leaf){return (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash.ToLowerInvariant()}
    if(Test-Path -LiteralPath $Path){throw "Not a file $Path"}
    return $null
}
if($From -and $From -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid previous version'}
$items=[Collections.Generic.List[object]]::new()
foreach($relative in ($Files|Sort-Object -Unique)){
    if($relative -cnotmatch '^(backend/.+\.py|data/.+\.json|client/((game|gui|aces)\.vromfs\.bin|win64/aces\.exe))$'){throw "Not a managed file $relative"}
    $before=Get-PatchDigest (Resolve-PatchInput $Baseline $relative)
    $after=Get-PatchDigest (Resolve-PatchInput $Updated $relative)
    if(!$after){throw "Missing target $relative"}
    if($before -ne $after){$items.Add([ordered]@{path=$relative;before=$before;after=$after})}
}
if(!$items.Count){throw 'No files changed'}
$manifest=[ordered]@{baseVersion=$BaseVersion;engine='2.61.0.11';version=$Version;from=($From ? $From : $null);notes=$Notes;files=$items}
$dir=[IO.Directory]::CreateDirectory($OutputDirectory)
$out=Join-Path $dir.FullName ($BaseVersion.EndsWith('+') ? 'patch_from_095plus.zip':'patch_from_095.zip')
$archive=[IO.Compression.ZipFile]::Open($out,[IO.Compression.ZipArchiveMode]::Create)
try{
    $stream=$archive.CreateEntry('patch.json').Open()
    try{$stream.Write([Text.Encoding]::UTF8.GetBytes(($manifest|ConvertTo-Json -Depth 5)))}finally{$stream.Dispose()}
    foreach($item in $items){
        $file=Resolve-PatchInput $Updated $item.path
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file,"files/$($item.path)")
    }
}finally{$archive.Dispose()}
Get-FileHash -Algorithm SHA256 -LiteralPath $out
