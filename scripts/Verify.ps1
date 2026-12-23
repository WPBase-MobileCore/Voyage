# Verifies block hashes, signatures and platform declarations without changing any trust store.
param([ValidateSet('Release','Debug','CoreCLR','MobileCore')][string]$Configuration='CoreCLR',[switch]$Legacy)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Security.Cryptography.Pkcs
$version=([xml](Get-Content "$PSScriptRoot\..\App\Package.appxmanifest" -Raw)).Package.Identity.Version
$folder=if($Legacy){(Resolve-Path "$PSScriptRoot\..\artifacts\$Configuration").Path}
        else{(Resolve-Path "$PSScriptRoot\..\artifacts\$version\$Configuration").Path}
$release=$Configuration -eq 'MobileCore'
$certName=if($release){'MobileCore-Signing-Cert.cer'}else{'WPBase-Test.cer'}
$cert=[Security.Cryptography.X509Certificates.X509Certificate2]::new("$folder\$certName")
if($release -and $cert.Thumbprint -ne '718A5E27677C6F4C33A2B9908A3A054239CA09A5'){throw 'Unexpected MobileCore signer'}
$verified=@()
function Read-PackagePart($archive,$name){
    $item=$archive.GetEntry($name)
    if(!$item){throw "Missing $name"}
    $stream=$item.Open()
    $mem=[IO.MemoryStream]::new()
    try{$stream.CopyTo($mem);return ,$mem.ToArray()}finally{$stream.Dispose();$mem.Dispose()}
}
foreach($app in Get-ChildItem -LiteralPath $folder -Recurse -Filter '*.appx'){
    $archive=[IO.Compression.ZipFile]::OpenRead($app.FullName)
    try{
        $raw=Read-PackagePart $archive 'AppxManifest.xml'
        [xml]$manifest=[Text.Encoding]::UTF8.GetString($raw).TrimStart([char]0xFEFF)
        $target=$manifest.Package.Dependencies.TargetDeviceFamily
        $arch=$manifest.Package.Identity.ProcessorArchitecture
        $min=[version]$target.MinVersion
        if($min -gt [version]'10.0.10240.0'){throw 'Unsupported dependency'}
        if($app.Name.StartsWith('Voyage_')){
            if(!$Legacy -and $manifest.Package.Identity.Version -ne $version){throw 'Unexpected version'}
            if($Configuration -in 'CoreCLR','MobileCore'){
                $deps=$manifest.Package.Dependencies.PackageDependency.Name
                if('Microsoft.NET.CoreRuntime.1.1' -notin $deps -or 'Microsoft.VCLibs.140.00' -notin $deps -or !$archive.GetEntry('entrypoint/Voyage.exe')){throw 'Incomplete CoreCLR package'}
            }
            if($manifest.Package.Identity.Name -cne 'WPBase.Voyage' -or $manifest.Package.Identity.Publisher -cne $cert.Subject){throw 'Unexpected package identity'}
            $verified+=$arch
            if($min -ne [version]'10.0.10240.0' -or $app.BaseName -notlike "*_$arch*"){throw "Wrong platform $arch $min"}
            $p7=Read-PackagePart $archive 'AppxSignature.p7x'
            $signed=[Security.Cryptography.Pkcs.SignedCms]::new()
            $signed.Decode([byte[]]$p7[4..($p7.Length-1)])
            $signed.CheckSignature($true)
            if($signed.SignerInfos[0].Certificate.Thumbprint -ne $cert.Thumbprint){throw 'Wrong certificate'}
            $blockmap=Read-PackagePart $archive 'AppxBlockMap.xml'
            $digest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($blockmap))
            if(![Convert]::ToHexString($signed.ContentInfo.Content).Contains($digest)){throw 'Unsigned block map'}
            [xml]$map=[Text.Encoding]::UTF8.GetString($blockmap).TrimStart([char]0xFEFF)
            foreach($item in $map.BlockMap.File){
                $buf=Read-PackagePart $archive $item.Name.Replace('\','/')
                $p=0
                foreach($block in $item.Block){
                    $len=[Math]::Min(65536,($buf.Length-$p))
                    $hash=[Security.Cryptography.SHA256]::Create()
                    try{$actual=[Convert]::ToBase64String($hash.ComputeHash($buf,$p,$len))}finally{$hash.Dispose()}
                    if($actual -ne $block.Hash){throw "Hash mismatch $($item.Name)"}
                    $p+=$len
                }
                if($p -ne $buf.Length){throw 'Length mismatch'}
            }
            Write-Output "$arch CMS and $($map.BlockMap.File.Count) files OK, SHA256 $((Get-FileHash -LiteralPath $app.FullName).Hash)"
        }
        Write-Output "$arch $($manifest.Package.Identity.Name) min=$min"
    }finally{$archive.Dispose()}
}
if(!$verified.Count){throw 'No Voyage package found'}
if($release -and (($verified | Sort-Object) -join ',') -ne 'arm,x64,x86'){throw 'Expected one package per architecture'}
