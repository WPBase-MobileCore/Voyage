# PowerShell 7. Generate a synthetic 61-minute single-file DASH pair with silent AAC.
[CmdletBinding()]
param([string]$Ffmpeg='ffmpeg',[switch]$SkipBuild)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot\..").Path
if(!$SkipBuild){& "$PSScriptRoot\Build.ps1" -Architecture x64 -Configuration Debug}
$work=New-Item -ItemType Directory -Path "$root\.local\hour-$([guid]::NewGuid())"
& $Ffmpeg -hide_banner -loglevel error -f lavfi -i 'color=c=0x387090:s=640x360:r=24,drawgrid=w=64:h=36:t=2:c=white@0.6,scroll=h=0.002' -t 3660 -an -c:v libx264 -preset veryfast -crf 32 -g 96 -bf 0 -movflags +dash+global_sidx -f mp4 "$work\picture.bin"
if($LASTEXITCODE){throw 'AVC fixture failed'}
& $Ffmpeg -hide_banner -loglevel error -f lavfi -i 'anullsrc=r=48000:cl=stereo' -t 3660 -c:a aac -movflags +dash+global_sidx -frag_duration 4000000 -f mp4 "$work\sound.bin"
if($LASTEXITCODE){throw 'AAC fixture failed'}
foreach($name in 'picture','sound'){
    $bytes=[IO.File]::ReadAllBytes("$work\$name.bin")
    $end=[Text.Encoding]::ASCII.GetString($bytes,0,65536).IndexOf('moof')-4
    if($end -le 0){throw "No fragments in $name"}
    @{end=$end;width=640;height=360;codecs='avc1'} | ConvertTo-Json -Compress | Set-Content "$work\$name.json" -Encoding UTF8
}
& "$PSScriptRoot\Regression.ps1" -Cases hour -SkipBuild -HourInput $work.FullName
