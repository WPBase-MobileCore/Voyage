param([string]$Test='dash',[string]$Platform='x64',[string]$Configuration='Debug')
$ErrorActionPreference='Stop'
$project=(Resolve-Path "$PSScriptRoot\..").Path
$target=Join-Path $project ".local\run-$Platform"
$source=if($Configuration -eq 'CoreCLR'){'CoreClrPackages'}else{'AppPackages'}
$bundle=Get-ChildItem "$project\App\$source" -Recurse -Filter "Voyage_*_${Platform}*.appx" | Where-Object { ($_.Name -like '*Debug*') -eq ($Configuration -eq 'Debug') } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if(!$bundle){throw 'Package missing'}
$current=Get-AppxPackage WPBase.Voyage
if($current -and (!$current.IsDevelopmentMode -or ($current.InstallLocation -notin @("$project\.local\run-x64","$project\.local\run-x86")))){throw 'Another installation exists'}
if($current) {
    Get-Process Voyage -ErrorAction SilentlyContinue | Where-Object { $_.Path.StartsWith($current.InstallLocation) } | Stop-Process
    Remove-AppxPackage -Package $current.PackageFullName -PreserveApplicationData
}
& 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.19041.0\x64\makeappx.exe' unpack /p $bundle.FullName /d $target /o | Select-Object -Last 2
if($LASTEXITCODE){throw 'Unpack failed'}
Add-AppxPackage -Register "$target\AppxManifest.xml" -ForceApplicationShutdown
$app=Get-AppxPackage WPBase.Voyage
$state=Join-Path $env:LOCALAPPDATA "Packages\$($app.PackageFamilyName)\LocalState"
[void](New-Item $state -ItemType Directory -Force)
if($Test -ne 'ui'){
    Set-Content "$state\test.txt" -Encoding Ascii -Value $Test
}
Start-Process explorer.exe "shell:AppsFolder\$($app.PackageFamilyName)!App"
Write-Output $state
