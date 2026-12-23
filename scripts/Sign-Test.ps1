# PowerShell 7. Create an ephemeral local test key. Never install trust or export a private key for distribution.
[CmdletBinding()]
param([ValidateSet('Release','Debug','CoreCLR')][string]$Configuration='Release')
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot\..").Path
$kit="${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.0.19041.0\x64"
$version=([xml](Get-Content "$root\App\Package.appxmanifest" -Raw)).Package.Identity.Version
$folder=Join-Path $root "artifacts\$version\$Configuration"
$source=if($Configuration -eq 'CoreCLR'){'CoreClrPackages'}else{'AppPackages'}
$inputs=@(Get-ChildItem -LiteralPath "$root\App\$source" -Filter "Voyage_${version}_*.appx" -File -Recurse | Where-Object {($_.Name -like '*Debug*') -eq ($Configuration -eq 'Debug')})
if(!$inputs.Count){throw 'No APPX found'}
if(Test-Path -LiteralPath $folder){throw 'Output exists. Preserve existing packages before re-signing.'}
[void](New-Item -Path $folder -ItemType Directory)
$crypt=[Security.Cryptography.RSA]::Create(2048)
$request=[Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=WPBase',$crypt,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
$oids=[Security.Cryptography.OidCollection]::new()
[void]$oids.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3'))
$request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($oids,$true))
$request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false,$false,0,$true))
$request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new([Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature,$true))
$cert=$request.CreateSelfSigned([DateTimeOffset]::Now.AddMinutes(-10),[DateTimeOffset]::Now.AddYears(1))
$pfx=Join-Path $root ('.local\'+[guid]::NewGuid().ToString()+'.pfx')
[void](New-Item "$root\.local" -ItemType Directory -Force)
try {
    [IO.File]::WriteAllBytes($pfx,$cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx))
    [IO.File]::WriteAllBytes("$folder\WPBase-Test.cer",$cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert))
    foreach($inputFile in $inputs){
        $out=Join-Path $folder $inputFile.Name
        Copy-Item -LiteralPath $inputFile.FullName -Destination $out
        & "$kit\signtool.exe" sign /fd SHA256 /f $pfx $out
        if($LASTEXITCODE){throw 'Signing failed'}
        $check=Get-AuthenticodeSignature -LiteralPath $out
        if($check.SignerCertificate.Thumbprint -ne $cert.Thumbprint){throw 'Wrong signing certificate'}
        Write-Output "$($inputFile.Name) signer $($check.SignerCertificate.Thumbprint) $($check.Status)"
        $arch=($inputFile.BaseName -split '_')[2]
        $deps=Join-Path $inputFile.DirectoryName "Dependencies\$arch"
        if(Test-Path -LiteralPath $deps){
            $dest=Join-Path $folder "Dependencies\$arch"
            [void](New-Item $dest -ItemType Directory -Force)
            foreach($package in Get-ChildItem -LiteralPath $deps -Filter '*.appx'){
                [void](New-Item -ItemType HardLink -Path (Join-Path $dest $package.Name) -Target $package.FullName)
            }
        }
        Get-FileHash -LiteralPath $out -Algorithm SHA256 | Format-List
    }
} finally {
    if(Test-Path -LiteralPath $pfx){Remove-Item -LiteralPath $pfx}
    $cert.Dispose()
    $crypt.Dispose()
}
