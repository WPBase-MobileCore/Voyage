[CmdletBinding()]
param(
    [ValidateSet('ARM','x86','x64')][string[]]$Architecture=@('ARM','x86','x64'),
    [ValidateSet('Release','Debug')][string]$Configuration='Release',
    [string]$MSBuild='C:\BT2017\MSBuild\15.0\Bin\MSBuild.exe',
    [switch]$CompileOnly,
    [switch]$CoreClr,
    [switch]$KeepIntermediate
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot\..").Path
$project=Join-Path $root 'App\Voyage.csproj'
$buildVersion=([xml](Get-Content "$root\Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if(!(Test-Path -LiteralPath $MSBuild)){
    $MSBuild=& "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -all -products '*' -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
}
if(!$MSBuild){throw 'MSBuild with UWP workloads required'}
$drive=[IO.DriveInfo]::new([IO.Path]::GetPathRoot($root))
$native=$Configuration -eq 'Release' -and !$CompileOnly -and !$CoreClr
foreach($cpu in $Architecture){
    $free=$drive.AvailableFreeSpace
    Write-Output "$cpu $Configuration ($([int]($free/1MB)) MiB free)"
    if(($native -and $free -lt 750MB) -or ($free -lt 320MB)){throw 'Insufficient disk space for this build'}
    $options=@($project,'/nologo','/v:minimal','/m:1',"/p:Version=$buildVersion","/p:Configuration=$Configuration","/p:Platform=$cpu")
    if($CompileOnly){$options+='/p:UseDotNetNativeToolchain=false';$options+='/p:GenerateAppxPackageOnBuild=false'}
    elseif($CoreClr){
        $options+='/p:UseDotNetNativeToolchain=false'
        $options+='/p:AppxPackageDirName=CoreClrPackages'
    }
    & $MSBuild @options /t:Restore
    if($LASTEXITCODE){throw 'NuGet restore failed'}
    & $MSBuild @options /t:Rebuild
    if($LASTEXITCODE){throw "Build failed ($cpu)"}
    if(!$KeepIntermediate -and ($native -or $CompileOnly -or $CoreClr)){
        foreach($kind in 'obj','bin'){
            $candidate=Join-Path $root "App\$kind\$cpu\$Configuration"
            if(Test-Path -LiteralPath $candidate){
                $resolved=(Resolve-Path -LiteralPath $candidate).Path
                if($resolved -ne "$root\App\$kind\$cpu\$Configuration"){throw 'Unexpected output path'}
                if((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected link'}
                Remove-Item -LiteralPath $resolved -Recurse -Force
            }
        }
    }
}
