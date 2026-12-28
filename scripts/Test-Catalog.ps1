param([Parameter(Mandatory)][string]$Verifier,[Parameter(Mandatory)][string]$Signed,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
if(Test-Path $Output){throw 'Use a new output directory'}
New-Item -ItemType Directory $Output|Out-Null
$report=[Collections.Generic.List[string]]::new()
$build='2.63.0.32-9501ac2dfa2269b3'
function Test-CatalogResult([string]$Label,[string]$Pub,[string]$Folder,[bool]$Success,[string]$Target=$build){
    $log=& $Verifier $Pub $Folder $Target 2>&1
    $exit=$LASTEXITCODE
    if(($exit -eq 0) -ne $Success){throw "$Label $exit $log"}
    "$Label  $log"|Add-Content "$Output/verification.log"
    $report.Add($Label)
}
foreach($v in 'v1','v2'){
    Test-CatalogResult "accepted $v" "$Signed/test-public.pem" "$Signed/$v/assets" $true
}
Test-CatalogResult 'refused unknown build' "$Signed/test-public.pem" "$Signed/v2/assets" $false '2.63.0.32-wrong'
$mock="$Output/mock"
Copy-Item "$Signed/v2/assets" $mock -Recurse
$signer=[Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
try{
    $pub="$Output/local-test.pem"
    [IO.File]::WriteAllText($pub,$signer.ExportSubjectPublicKeyInfoPem())
    Test-CatalogResult 'refused untrusted key' $pub $mock $false
    $index=[IO.File]::ReadAllText("$mock/catalog.json")
    function Test-CatalogChange([string]$Label,[string]$Json){
        $data=[Text.Encoding]::UTF8.GetBytes($Json)
        $sig=$signer.SignData($data,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
        [IO.File]::WriteAllBytes("$mock/catalog.json",$data)
        [IO.File]::WriteAllText("$mock/catalog.json.sig",[Convert]::ToBase64String($sig))
        Test-CatalogResult $Label $pub $mock $false
    }
    Test-CatalogChange 'wrong origin' $index.Replace('github.com','github.com.invalid')
    Test-CatalogChange 'wrong product' $index.Replace('OpenWT-GroundCrew-Updates','OpenWT-GroundCrew')
    Test-CatalogChange 'duplicate property' ($index -replace '"schema"\s*:', '"schema":2,"schema":')
    Test-CatalogChange 'unknown property' ($index -replace '"schema"\s*:', '"extra":1,"schema":')
    Test-CatalogChange 'invalid API' ($index -replace '"apiVersion"\s*:\s*2','"apiVersion":1')
    Test-CatalogChange 'paired as native' $index.Replace('"paired"','"native"')
    Test-CatalogChange 'traversal' $index.Replace('groundcrew.sample.zip','../groundcrew.sample.zip')
    Test-CatalogChange 'odd dependency' ($index -replace '"dependencies"\s*:\s*\[\s*\]','"dependencies":["bad id"]')
    Test-CatalogChange 'false dependency' ($index -replace '"dependencies"\s*:\s*\[\s*\]','"dependencies":["test.dep"]')
    Test-CatalogChange 'oversize' ($index -replace '"size"\s*:\s*[0-9]+','"size":999999999')
    Copy-Item "$Signed/v2/assets/catalog.json*" $mock -Force
    $bytes=[IO.File]::ReadAllBytes("$mock/groundcrew.sample.zip")
    $bytes[23]=$bytes[23] -bxor 1
    [IO.File]::WriteAllBytes("$mock/groundcrew.sample.zip",$bytes)
    Test-CatalogResult 'attachment edited' "$Signed/test-public.pem" $mock $false
    Copy-Item "$Signed/v2/assets/groundcrew.sample.zip" $mock -Force
    Rename-Item -LiteralPath "$mock/wop.fc.adapter.zip" -NewName 'adapter.absent'
    Test-CatalogResult 'missing adapter' "$Signed/test-public.pem" $mock $false
    $report|ConvertTo-Json|Set-Content "$Output/passed.json"
    $report
}finally{$signer.Dispose()}
