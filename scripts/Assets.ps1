Add-Type -AssemblyName System.Drawing
$folder = Join-Path $PSScriptRoot '..\App\Assets'
[void](New-Item -ItemType Directory -Force -Path $folder)
foreach ($item in @('Icon,44,44','Tile,150,150','Store,50,50','Splash,620,300')) {
    $name,$w,$h = $item.Split(',')
    $bitmap = [Drawing.Bitmap]::new([int]$w,[int]$h)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.TranslateTransform(($w-$h)/2,0)
    $g.ScaleTransform(($h/100),($h/100))
    $g.DrawArc([Drawing.Pen]::new([Drawing.Color]::Turquoise,6),12,12,76,76,53,251)
    $g.FillPolygon([Drawing.Brushes]::White, [Drawing.Point[]]@([Drawing.Point]::new(39,26),[Drawing.Point]::new(77,50),[Drawing.Point]::new(39,74)))
    $g.FillEllipse([Drawing.Brushes]::Coral,74,16,12,12)
    $bitmap.Save((Join-Path $folder "$name.png"), [Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose()
    $bitmap.Dispose()
}
