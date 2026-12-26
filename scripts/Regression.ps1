# PowerShell 7. Only the unpacked debug Preview is registered. No account writes.
[CmdletBinding()]
param([string[]]$Cases=@('journey','compat','dash','mp4','live','flv','parts'),[switch]$SkipBuild,[string]$HourInput)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot\..").Path
dotnet run --project "$root\Tests\Probe.csproj" -- regression
if($LASTEXITCODE){throw 'Core regression failed'}
if(!$SkipBuild){& "$PSScriptRoot\Build.ps1" -Architecture x64 -Configuration Debug}
foreach($case in $Cases){
    if($case -notin 'journey','compat','dash','mp4','live','flv','soak','account-read','hour','parts'){throw 'Unknown case'}
    $start=Get-Date
    $extra=@()
    if($case -eq 'hour'){
        if(!$HourInput){throw 'Run scripts/Hour.ps1 to generate the fixtures'}
        $extra=@('-HourInput',$HourInput)
    }
    $deployment=powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\Desktop.ps1" $case x64 Debug -Preview @extra
    if($LASTEXITCODE){throw 'Preview deployment failed'}
    $state=$deployment[-1]
    $path=Join-Path $state 'result.txt'
    $limit=if($case -eq 'hour'){3800}elseif($case -eq 'soak'){360}else{125}
    $ok=$false
    do{
        Start-Sleep -Seconds 1
        if((Test-Path "$state\crash.txt") -and (Get-Item "$state\crash.txt").LastWriteTime -gt $start){throw "$case crashed"}
        $file=Get-Item -LiteralPath $path -ErrorAction SilentlyContinue
        if(!$file -or $file.LastWriteTime -lt $start){continue}
        $lines=@(Get-Content -LiteralPath $path -Encoding UTF8 -ErrorAction SilentlyContinue)
        if($lines[0] -ne "$case started"){continue}
        if($lines -match 'Exception|FAILED'){break}
        if($case -in 'journey','compat','soak','hour','parts'){$ok='PASS' -in $lines}
        elseif($case -eq 'account-read'){$ok=@($lines -match ' OK$').Count -eq 7;if($lines.Count -ge 8 -or $lines -match 'no active session'){break}}
        else{
            $playing=@($lines -match '^Playing [0-9.]+ [1-9][0-9]*x[1-9]')
            if($playing.Count -ge 3){
                $last=[double]($playing[-1].Split(' ')[1])
                $ok=$last -gt $(if($case -in 'dash','mp4'){91000}else{13000})
            }
        }
    }until($ok -or ((Get-Date)-$start).TotalSeconds -gt $limit)
    if(!$ok){throw "$case failed. Inspect $path"}
    Copy-Item -LiteralPath $path -Destination "$root\.local\verified-$case.txt"
    Write-Output "$case PASS"
}
