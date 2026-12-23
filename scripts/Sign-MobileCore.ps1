# PowerShell 7. Repackage locally built, verified CoreCLR artifacts for the MobileCore publisher.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot\..").Path
$kit="${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.0.19041.0\x64"
$version=([xml](Get-Content "$root\App\Package.appxmanifest" -Raw)).Package.Identity.Version
$src="$root\artifacts\$version\CoreCLR"
$dest="$root\artifacts\$version\MobileCore"
$cert=Get-Item Cert:\CurrentUser\My\718A5E27677C6F4C33A2B9908A3A054239CA09A5
if(!$cert.HasPrivateKey -or $cert.Subject -cne 'CN=MegaApp-UwpProbe-Test' -or !(Test-Certificate -Cert $cert -Policy Authenticode)){
    throw 'Expected the trusted MobileCore code signing certificate with its private key'
}
if(Test-Path -LiteralPath $dest){throw 'Preserve previous MobileCore output before signing'}
foreach($cpu in 'ARM','x86','x64'){
    $input="$src\Voyage_${version}_$cpu.appx"
    if(!(Test-Path -LiteralPath $input)){throw "Missing locally built package: $cpu"}
    $archive=[IO.Compression.ZipFile]::OpenRead($input)
    try{
        $reader=[IO.StreamReader]::new($archive.GetEntry('AppxManifest.xml').Open())
        try{$manifest=[xml]$reader.ReadToEnd()}finally{$reader.Dispose()}
        $identity=$manifest.Package.Identity
        if($identity.Name -cne 'WPBase.Voyage' -or $identity.Version -ne $version -or $identity.ProcessorArchitecture -ne $cpu){throw "Unexpected input identity: $cpu"}
        if([version]$manifest.Package.Dependencies.TargetDeviceFamily.MinVersion -gt [version]'10.0.10240.0'){throw "Unsupported input minimum version: $cpu"}
        if(!$archive.GetEntry('AppxBlockMap.xml')){throw "Missing block map: $cpu"}
    }finally{$archive.Dispose()}
}
$drive=[IO.DriveInfo]::new([IO.Path]::GetPathRoot($root))
if($drive.AvailableFreeSpace -lt 320MB){throw 'Insufficient free disk space'}
[void](New-Item $dest -ItemType Directory)
[IO.File]::WriteAllBytes("$dest\MobileCore-Signing-Cert.cer",$cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert))
foreach($cpu in 'ARM','x86','x64'){
    $name="Voyage_${version}_$cpu.appx"
    $stage=New-Item -Path "$root\.local\pack-$([guid]::NewGuid())" -ItemType Directory
    try{
        $zip=[IO.Compression.ZipFile]::OpenRead("$src\$name")
        try{
            # Only take payload files. MakeAppx and SignTool regenerate the entire package footprint.
            $reader=[IO.StreamReader]::new($zip.GetEntry('AppxBlockMap.xml').Open())
            try{$map=[xml]$reader.ReadToEnd()}finally{$reader.Dispose()}
            foreach($file in $map.BlockMap.File){
                $path=[IO.Path]::GetFullPath((Join-Path $stage.FullName $file.Name))
                if(!$path.StartsWith($stage.FullName+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Unexpected extraction path'}
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
                [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($file.Name.Replace('\','/')),$path)
            }
        }finally{$zip.Dispose()}
        $manifest=Join-Path $stage.FullName 'AppxManifest.xml'
        $xml=[xml](Get-Content -LiteralPath $manifest -Raw)
        $id=$xml.Package.Identity
        if($id.Name -cne 'WPBase.Voyage' -or $id.Publisher -cne 'CN=WPBase' -or $id.ProcessorArchitecture -ne $cpu -or $id.Version -ne $version){throw 'Unexpected build identity'}
        $id.Publisher=$cert.Subject
        $xml.Save($manifest)
        & "$kit\makeappx.exe" pack /d $stage.FullName /p "$dest\$name" /no /h SHA256 | Select-Object -Last 4
        if($LASTEXITCODE){throw "Packing failed: $cpu"}
    }finally{
        if($stage.Parent.FullName -eq "$root\.local" -and $stage.Name -match '^pack-[a-f0-9-]{36}$' -and !$stage.LinkType){
            Remove-Item -LiteralPath $stage.FullName -Recurse
        }
    }
    & "$kit\signtool.exe" sign /fd SHA256 /sha1 $cert.Thumbprint "$dest\$name"
    if($LASTEXITCODE){throw "Signing failed: $cpu"}
    & "$kit\signtool.exe" verify /pa "$dest\$name"
    if($LASTEXITCODE){throw "Signature verification failed: $cpu"}
    $deps=New-Item "$dest\Dependencies\$cpu" -ItemType Directory -Force
    foreach($dep in 'Microsoft.NET.CoreRuntime.1.1.appx',"Microsoft.VCLibs.$cpu.14.00.appx"){
        $path="$src\Dependencies\$cpu\$dep"
        $sig=Get-AuthenticodeSignature -LiteralPath $path
        if($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notlike 'CN=Microsoft Corporation,*'){throw "Invalid framework signature: $dep"}
        [void](New-Item -ItemType HardLink -Path (Join-Path $deps.FullName $dep) -Target $path)
    }
}
& "$PSScriptRoot\Verify.ps1" -Configuration MobileCore
