param([string]$Test='dash',[string]$Platform='x64',[string]$Configuration='Debug',[switch]$Preview,[string]$HourInput)
$ErrorActionPreference='Stop'
$project=(Resolve-Path "$PSScriptRoot\..").Path
# Preview registers next to an installed release instead of replacing it.
$name=if($Preview){'WPBase.Voyage.Preview'}else{'WPBase.Voyage'}
$target=Join-Path $project $(if($Preview){".local\preview-$Platform"}else{".local\run-$Platform"})
$source=if($Configuration -eq 'CoreCLR'){'CoreClrPackages'}else{'AppPackages'}
$bundle=Get-ChildItem "$project\App\$source" -Recurse -Filter "Voyage_*_${Platform}*.appx" | Where-Object { ($_.Name -like '*Debug*') -eq ($Configuration -eq 'Debug') } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if(!$bundle){throw 'Package missing'}
$current=Get-AppxPackage $name
if($current -and (!$current.IsDevelopmentMode -or !$current.InstallLocation.StartsWith("$project\.local\"))){throw 'Another installation exists'}
if($current) {
    Get-Process Voyage -ErrorAction SilentlyContinue | Where-Object { $_.Path.StartsWith($current.InstallLocation) } | Stop-Process
    Remove-AppxPackage -Package $current.PackageFullName -PreserveApplicationData
}
& 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.19041.0\x64\makeappx.exe' unpack /p $bundle.FullName /d $target /o | Select-Object -Last 2
if($LASTEXITCODE){throw 'Unpack failed'}
if($Preview){
    $file="$target\AppxManifest.xml"
    $xml=[xml](Get-Content -LiteralPath $file -Raw -Encoding UTF8)
    $xml.Package.Identity.Name=$name
    $xml.Save($file)
}
Add-AppxPackage -Register "$target\AppxManifest.xml" -ForceApplicationShutdown
$app=Get-AppxPackage $name
$state=Join-Path $env:LOCALAPPDATA "Packages\$($app.PackageFamilyName)\LocalState"
[void](New-Item $state -ItemType Directory -Force)
if($Test -eq 'hour'){
    if(!$Preview -or !$HourInput){throw 'Hour tests require Preview and local fixtures'}
    foreach($file in 'picture.bin','picture.json','sound.bin','sound.json'){
        Copy-Item -LiteralPath (Join-Path $HourInput $file) -Destination (Join-Path $state "hour-$file")
    }
}
if($Test -ne 'ui'){
    Set-Content "$state\test.txt" -Encoding Ascii -Value $Test
}
Start-Process explorer.exe "shell:AppsFolder\$($app.PackageFamilyName)!App"
Write-Output $state
