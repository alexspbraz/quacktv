# Draws the application icon (a screen with a play mark and two aerials) into src\QuackTV.App\Assets\quacktv.ico.
# Needs only Windows PowerShell or pwsh; run again after changing the drawing.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($size in $sizes) {
    $bitmap = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform($size / 256, $size / 256)   # drawn once on a 256 grid

    $amber = [Drawing.Color]::FromArgb(255, 255, 200, 61)
    $dark = [Drawing.Color]::FromArgb(255, 26, 28, 33)
    $pen = New-Object Drawing.Pen $amber, 18
    $pen.StartCap = $pen.EndCap = 'Round'
    $g.DrawLine($pen, 78, 22, 128, 68)
    $g.DrawLine($pen, 178, 22, 128, 68)

    $body = New-Object Drawing.Drawing2D.GraphicsPath
    $x, $y, $w, $h, $r = 10, 62, 236, 184, 44
    $body.AddArc($x, $y, $r, $r, 180, 90)
    $body.AddArc($x + $w - $r, $y, $r, $r, 270, 90)
    $body.AddArc($x + $w - $r, $y + $h - $r, $r, $r, 0, 90)
    $body.AddArc($x, $y + $h - $r, $r, $r, 90, 90)
    $body.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush $amber), $body)
    $g.FillRectangle((New-Object Drawing.SolidBrush $dark), 34, 86, 188, 136)
    $play = [Drawing.Point[]]@((New-Object Drawing.Point 102, 114), (New-Object Drawing.Point 172, 154), (New-Object Drawing.Point 102, 194))
    $g.FillPolygon((New-Object Drawing.SolidBrush $amber), $play)

    $stream = New-Object IO.MemoryStream
    $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bitmap.Dispose()
    , $stream.ToArray()
}

$out = Join-Path $PSScriptRoot '..\src\QuackTV.App\Assets\quacktv.ico'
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
