# Redraws assets\icon.ico. Only needed when the icon design changes.
Add-Type -AssemblyName System.Drawing
$out = Join-Path (Split-Path $PSScriptRoot) 'assets\icon.ico'
$pngs = foreach ($size in 16, 24, 32, 48, 64, 128, 256) {
    $bmp = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform($size / 64, $size / 64)
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc(1, 1, 26, 26, 180, 90); $path.AddArc(37, 1, 26, 26, 270, 90)
    $path.AddArc(37, 37, 26, 26, 0, 90); $path.AddArc(1, 37, 26, 26, 90, 90); $path.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 24, 27, 33))), $path)
    $amber = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 240, 166, 60))
    # Level bars mirrored around the middle, like a sound wave seen through a crosshair.
    $x = 11
    foreach ($h in 12, 26, 42, 26, 12) { $g.FillRectangle($amber, $x, 32 - $h / 2, 6, $h); $x += 9 }
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    , @{ Size = $size; Bytes = $ms.ToArray() }
}
$w = New-Object IO.BinaryWriter ([IO.File]::Create($out))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$pngs.Count)
$offset = 6 + 16 * $pngs.Count
foreach ($p in $pngs) {
    $w.Write([byte]($p.Size % 256)); $w.Write([byte]($p.Size % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$p.Bytes.Length); $w.Write([uint32]$offset)
    $offset += $p.Bytes.Length
}
foreach ($p in $pngs) { $w.Write([byte[]]$p.Bytes) }
$w.Close()