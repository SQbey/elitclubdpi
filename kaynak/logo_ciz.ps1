# logo.png ve sqbey.ico dosyalarini cizer
Add-Type -AssemblyName System.Drawing
$b = New-Object Drawing.Bitmap 256, 256
$g = [Drawing.Graphics]::FromImage($b)
$g.SmoothingMode = 'AntiAlias'
$g.TextRenderingHint = 'AntiAliasGridFit'

$altin = [Drawing.Color]::FromArgb(255, 232, 190, 90)
$zemin = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 18, 18, 26))
$firca = New-Object Drawing.SolidBrush $altin
$g.FillEllipse($zemin, 4, 4, 248, 248)
$g.DrawEllipse((New-Object Drawing.Pen $altin, 7), 8, 8, 240, 240)

# tac
$tac = [Drawing.Point[]]@(
    (New-Object Drawing.Point 88, 78), (New-Object Drawing.Point 84, 40), (New-Object Drawing.Point 108, 58),
    (New-Object Drawing.Point 128, 30), (New-Object Drawing.Point 148, 58), (New-Object Drawing.Point 172, 40),
    (New-Object Drawing.Point 168, 78))
$g.FillPolygon($firca, $tac)

$orta = New-Object Drawing.StringFormat
$orta.Alignment = 'Center'
$orta.LineAlignment = 'Center'
$buyuk = New-Object Drawing.Font 'Segoe UI', 50, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)
$kucuk = New-Object Drawing.Font 'Segoe UI', 26, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)
$g.DrawString('elitclub', $buyuk, [Drawing.Brushes]::White, (New-Object Drawing.RectangleF 0, 108, 256, 80), $orta)
$g.Dispose()

$png = Join-Path $PSScriptRoot 'logo.png'
$b.Save($png, [Drawing.Imaging.ImageFormat]::Png)

# PNG'yi ICO kabina koy
$veri = [IO.File]::ReadAllBytes($png)
$akis = [IO.File]::Create((Join-Path $PSScriptRoot 'sqbey.ico'))
$y = New-Object IO.BinaryWriter $akis
$y.Write([uint16]0); $y.Write([uint16]1); $y.Write([uint16]1)
$y.Write([byte]0); $y.Write([byte]0); $y.Write([byte]0); $y.Write([byte]0)
$y.Write([uint16]1); $y.Write([uint16]32)
$y.Write([uint32]$veri.Length); $y.Write([uint32]22)
$y.Write($veri)
$y.Close()
$b.Dispose()
