# Draws the application icon (a duck on a little TV) into windows\QuackTV.App\Assets\quacktv.ico.
# Needs only Windows PowerShell or pwsh; run again after changing the drawing.
# -Preview <file.png> also saves the icon at several sizes on dark and light backgrounds.
param([string]$Preview)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function Get-Color([string]$hex) { [Drawing.ColorTranslator]::FromHtml($hex) }
function New-Brush([string]$hex) { New-Object Drawing.SolidBrush (Get-Color $hex) }
function New-Pen([string]$hex, [float]$width) {
    $pen = New-Object Drawing.Pen (Get-Color $hex), $width
    $pen.StartCap = $pen.EndCap = 'Round'
    $pen.LineJoin = 'Round'
    $pen
}
function New-RoundedBox([float]$x, [float]$y, [float]$w, [float]$h, [float]$d) {
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $path
}

function New-IconBitmap([int]$size) {
    $bitmap = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.ScaleTransform($size / 256, $size / 256)   # drawn once on a 256 grid

    # Small sizes drop the aerials and use the whole square, so the duck stays readable.
    $small = $size -le 32
    if ($small) {
        $frame = New-RoundedBox 0 0 256 256 72
        $screen = New-RoundedBox 18 18 220 220 48
    }
    else {
        $aerial = New-Pen '#2563C9' 14
        $g.DrawLine($aerial, 78, 14, 128, 58)
        $g.DrawLine($aerial, 178, 14, 128, 58)
        $g.FillEllipse((New-Brush '#2563C9'), 66, 2, 24, 24)
        $g.FillEllipse((New-Brush '#2563C9'), 166, 2, 24, 24)
        $frame = New-RoundedBox 4 46 248 208 68
        $screen = New-RoundedBox 22 64 212 172 44
    }
    $g.FillPath((New-Brush '#2563C9'), $frame)
    $g.FillPath((New-Brush '#8FD3FF'), $screen)

    # The duck sits in the screen, cut off by its lower edge like a bird on the water.
    $g.SetClip($screen)
    if ($small) { $g.TranslateTransform(128, 140); $g.ScaleTransform(1.22, 1.22); $g.TranslateTransform(-128, -150) }
    $yellow = New-Brush '#FFD23F'
    $line = New-Pen '#B9770E' 5

    $g.FillEllipse($yellow, 38, 176, 176, 110)          # body
    $g.DrawEllipse($line, 38, 176, 176, 110)
    $g.FillEllipse($yellow, 62, 88, 112, 112)           # head
    $g.DrawArc($line, 62, 88, 112, 112, 130, 285)
    $tuft = New-Object Drawing.Drawing2D.GraphicsPath
    $tuft.AddBezier(104, 92, 104, 74, 118, 68, 132, 74)
    $tuft.AddBezier(132, 74, 120, 76, 118, 82, 122, 90)
    $g.FillPath($yellow, $tuft)
    $g.DrawPath($line, $tuft)

    $bill = New-Object Drawing.Drawing2D.GraphicsPath
    $bill.AddBezier(152, 130, 178, 122, 188, 142, 220, 140)
    $bill.AddBezier(220, 140, 224, 158, 196, 174, 154, 166)
    $bill.AddBezier(154, 166, 144, 154, 144, 142, 152, 130)
    $bill.CloseFigure()
    $g.FillPath((New-Brush '#FF8A1E'), $bill)
    $g.DrawPath((New-Pen '#B9540E' 5), $bill)
    $g.DrawBezier((New-Pen '#B9540E' 4), 154, 150, 170, 154, 192, 152, 214, 144)   # mouth

    $eye = if ($small) { 30 } else { 24 }
    $g.FillEllipse((New-Brush '#14161B'), 138 - $eye / 2, 122 - $eye / 2, $eye, $eye)
    $g.FillEllipse((New-Brush '#FFFFFF'), 138, 114, 8, 8)

    $g.Dispose()
    $bitmap
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($size in $sizes) {
    $bitmap = New-IconBitmap $size
    $stream = New-Object IO.MemoryStream
    $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    , $stream.ToArray()
}

$out = Join-Path $PSScriptRoot '..\QuackTV.App\Assets\quacktv.ico'
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
$ico = New-Object IO.MemoryStream
$writer = New-Object IO.BinaryWriter $ico
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $side = [byte]($sizes[$i] % 256)   # 0 means 256
    $writer.Write($side); $writer.Write($side); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $writer.Write([byte[]]$image) }
[IO.File]::WriteAllBytes($out, $ico.ToArray())
Write-Host "wrote $out"

if ($Preview) {
    $sheet = New-Object Drawing.Bitmap 520, 560
    $g = [Drawing.Graphics]::FromImage($sheet)
    $g.Clear((Get-Color '#202020'))
    $g.FillRectangle((New-Brush '#F3F3F3'), 0, 420, 520, 140)
    $big = New-IconBitmap 256; $g.DrawImageUnscaled($big, 20, 20); $big.Dispose()
    $mid = New-IconBitmap 128; $g.DrawImageUnscaled($mid, 340, 84); $mid.Dispose()
    foreach ($row in 320, 460) {
        $x = 30
        foreach ($size in 64, 48, 32, 24, 20, 16) {
            $b = New-IconBitmap $size; $g.DrawImageUnscaled($b, $x, $row); $b.Dispose()
            $x += $size + 28
        }
    }
    $g.Dispose()
    $sheet.Save($Preview, [Drawing.Imaging.ImageFormat]::Png)
    $sheet.Dispose()
}
