[CmdletBinding()]
param(
    [Parameter(Position = 0, Mandatory)][ValidateSet('ARM', 'x86', 'x64')][string]$Architecture,
    [Parameter(Position = 1, Mandatory)][ValidateSet('Debug', 'Release')][string]$Configuration,
    [Parameter(Position = 2, Mandatory)][string]$MSBuild,
    [Parameter(Position = 3, Mandatory)][string]$TargetSdk
)

$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot 'Build.ps1'
$previousTargetSdk = $env:TargetPlatformVersion
try {
    # MobileCoreSDK defaults to 15063 unless MSBuild receives the runner SDK. Align
    # referenced projects with the app's installed SDK without editing project files.
    $env:TargetPlatformVersion = $TargetSdk
    & $build -Architecture $Architecture -Configuration $Configuration -MSBuild $MSBuild -KeepIntermediate
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $Architecture" }
} finally {
    $env:TargetPlatformVersion = $previousTargetSdk
}
Write-Host "CI wrapper verified $Architecture $Configuration with target SDK $TargetSdk."
