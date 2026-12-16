# Offline OWNER tool. The application never executes this script or accesses private keys.
# This signs a settings catalog, not an application update. Do not use Sign-ApplicationUpdate.ps1 for catalogs.
param(
    [Parameter(Mandatory)][string]$CatalogPath,
    [string]$PrivateKeyPath,[switch]$VerifyOnly,
    [string]$CorePath=(Join-Path $PSScriptRoot '../RenoDXMfgUnlocker/bin/Release/net8.0-windows/RenoDX MFG Unlocker.dll'),
    [string]$ExpectedPublicFingerprint='BE25A13FB00FDE3126CC939C250B4937EE8A5C3D90B9255E8A131B10C1A20BA7'
)
$ErrorActionPreference='Stop'
if($PSVersionTable.PSVersion -lt [version]'7.4'){throw 'Use PowerShell 7.4 or newer (.NET 8+).'}
$catalog=(Resolve-Path -LiteralPath $CatalogPath).Path
if($VerifyOnly){
    if((Get-Item -LiteralPath $catalog).Length -gt 1MB -or (Get-Item -LiteralPath ($catalog+'.sig')).Length -gt 1024){throw 'Size limit'}
    $core=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CorePath).Path)
    $type=$core.GetType('RenoDXMfgUnlocker.MfgHostCatalog',$true)
    $null=$type.GetMethod('Verify',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,[object[]]@([IO.File]::ReadAllBytes($catalog),[IO.File]::ReadAllBytes($catalog+'.sig'),$null))
    Write-Output 'Verified v2 owner signature and catalog schema'
    return
}
$keyFile=(Resolve-Path -LiteralPath $PrivateKeyPath).Path
$sourceRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent)).TrimEnd('\')
if($keyFile.StartsWith($sourceRoot+'\',[StringComparison]::OrdinalIgnoreCase) -or @($keyFile.Split('\')|Where-Object {$_ -in @('outputs','bin','obj','.git')}).Count){throw 'Private key must remain outside project and output directories.'}
for($ancestor=[IO.Path]::GetDirectoryName($keyFile);$ancestor;$ancestor=[IO.Path]::GetDirectoryName($ancestor)){if(Test-Path -LiteralPath (Join-Path $ancestor '.git')){throw 'Private keys inside a Git repository are forbidden.'}}
if(Test-Path -LiteralPath ($catalog+'.sig')){throw 'Existing signatures are never overwritten.'}
if((Get-Item -LiteralPath $catalog).Length -gt 1MB){throw 'Catalog exceeds size limit.'}
$bytes=[IO.File]::ReadAllBytes($catalog)
$json=[Text.Json.JsonDocument]::Parse([ReadOnlyMemory[byte]]::new($bytes))
try {if($json.RootElement.GetProperty('KeyId').GetString() -cne 'owner-release-2026'){throw 'Expected owner-release-2026 KeyId.'}}finally{$json.Dispose()}
$pem=[IO.File]::ReadAllText($keyFile)
if(-not $pem.Contains('-----BEGIN ENCRYPTED PRIVATE KEY-----')){throw 'Use the existing encrypted PKCS#8 owner key.'}
if(-not ('RenoDX.Publisher.OwnerReleaseKeyCrypto' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'OwnerReleaseKeyCrypto.cs')}
$password=Read-Host 'Owner key passphrase (local only)' -AsSecureString
try{$rsa=[RenoDX.Publisher.OwnerReleaseKeyCrypto]::Unlock($pem,$password)}finally{$password.Dispose();$pem=$null}
try {
    $fingerprint=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($rsa.ExportSubjectPublicKeyInfo()))
    if($fingerprint -cne $ExpectedPublicFingerprint.ToUpperInvariant()){throw 'Public key fingerprint mismatch.'}
    $domain=[Text.Encoding]::UTF8.GetBytes("RenoDX MFG Host Settings Catalog v2`n")
    $data=[byte[]]::new($domain.Length+$bytes.Length);[Array]::Copy($domain,0,$data,0,$domain.Length);[Array]::Copy($bytes,0,$data,$domain.Length,$bytes.Length)
    $signature=$rsa.SignData($data,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pss)
    # Validate constraints with exactly the application's production trust before publishing a signature.
    $core=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CorePath).Path)
    $type=$core.GetType('RenoDXMfgUnlocker.MfgHostCatalog',$true)
    $flags=[Reflection.BindingFlags]'Static,NonPublic'
    $null=$type.GetMethod('Verify',$flags).Invoke($null,[object[]]@($bytes,$signature,$null))
    $output=[IO.File]::Open($catalog+'.sig',[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$output.Write($signature);$output.Flush($true)}finally{$output.Dispose()}
    Write-Output ('Catalog signature created: '+$catalog+'.sig')
    Write-Output ('Catalog SHA-256: '+[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)))
}finally{$rsa.Dispose()}
