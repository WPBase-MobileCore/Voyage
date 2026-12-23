# Render transparent UWP logos from a single path using Windows PowerShell 5.1.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore
$folder=(Resolve-Path "$PSScriptRoot\..\App\Assets").Path
$svg=[xml](Get-Content "$folder\BilibiliMark.svg" -Raw)
$path=[Windows.Media.Geometry]::Parse($svg.svg.path.d)
foreach($item in 'Icon,44,44,34','Store,50,50,40','Small,71,71,48','Tile,150,150,96','Large,310,310,160','Wide,310,150,96','Splash,620,300,134'){
    $name,$width,$height,$size=$item.Split(',')
    $visual=New-Object Windows.Media.DrawingVisual
    $ctx=$visual.RenderOpen()
    $ctx.PushTransform([Windows.Media.TranslateTransform]::new(($width-$size)/2,($height-$size)/2))
    $ctx.PushTransform([Windows.Media.ScaleTransform]::new(($size/24),($size/24)))
    $ctx.DrawGeometry([Windows.Media.Brushes]::White,$null,$path)
    $ctx.Pop()
    $ctx.Pop()
    $ctx.Close()
    $surface=[Windows.Media.Imaging.RenderTargetBitmap]::new($width,$height,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $surface.Render($visual)
    $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($surface))
    $output=[IO.File]::Create("$folder\Bilibili$name.png")
    try{$encoder.Save($output)}finally{$output.Dispose()}
}
