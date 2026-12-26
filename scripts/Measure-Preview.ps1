# Optional desktop counters for a running Hour.ps1 session. No process IDs in output.
[CmdletBinding()]
param([int]$IntervalSeconds=30)
$ErrorActionPreference='Stop'
if($IntervalSeconds -lt 5){throw 'Use a sample interval of at least five seconds'}
$folder=(Resolve-Path "$PSScriptRoot\..\.local\preview-x64").Path
$instances=@(Get-Process Voyage | Where-Object {$_.Path.StartsWith("$folder\",[StringComparison]::OrdinalIgnoreCase)})
if($instances.Count -ne 1){throw 'Expected one x64 Preview process'}
$app=$instances[0]
$result=(Get-Item "$env:LOCALAPPDATA\Packages\WPBase.Voyage.Preview_*\LocalState\result.txt").FullName
$csv="$PSScriptRoot\..\.local\hour-counters.csv"
if((Get-Content -LiteralPath $result -First 1) -ne 'hour started'){throw 'Start an hour test first'}
$started=$false
while(!$app.HasExited){
    $lines=Get-Content -LiteralPath $result
    if($lines[0] -ne 'hour started' -or $lines[-1] -match 'PASS|FAILED' -or $lines -match 'Exception'){break}
    $app.Refresh()
    $gpu=@(Get-CimInstance -ClassName Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory | Where-Object Name -Like "pid_$($app.Id)_*")
    $point=[pscustomobject]@{
        ElapsedSeconds=[int]((Get-Date)-$app.StartTime).TotalSeconds
        WorkingSetBytes=$app.WorkingSet64
        PrivateBytes=$app.PrivateMemorySize64
        Handles=$app.HandleCount
        GpuCommittedBytes=($gpu|Measure-Object TotalCommitted -Sum).Sum
        GpuDedicatedBytes=($gpu|Measure-Object DedicatedUsage -Sum).Sum
        GpuSharedBytes=($gpu|Measure-Object SharedUsage -Sum).Sum
    }
    $point|Export-Csv -LiteralPath $csv -Append:([bool]$started)
    $started=$true
    Start-Sleep -Seconds $IntervalSeconds
}
