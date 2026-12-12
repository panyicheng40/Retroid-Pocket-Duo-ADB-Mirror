Add-Type -AssemblyName System.Drawing

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = $size / 256.0
    # rounded dark background
    $r = [int](56 * $s)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $x = [int](8 * $s); $y = [int](8 * $s); $w = [int](240 * $s); $h = [int](240 * $s)
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $bg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 14, 18, 26))
    $g.FillPath($bg, $path)
    $penEdge = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 44, 56, 78), [float](6 * $s))
    $g.DrawPath($penEdge, $path)

    # two "screens": main landscape + secondary below
    $accent = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 91, 140, 255))
    $muted = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 60, 78, 112))

    $sr = [int](12 * $s)
    $p1 = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d1 = $sr * 2
    $x1 = [int](60 * $s); $y1 = [int](62 * $s); $w1 = [int](136 * $s); $h1 = [int](84 * $s)
    $p1.AddArc($x1, $y1, $d1, $d1, 180, 90)
    $p1.AddArc($x1 + $w1 - $d1, $y1, $d1, $d1, 270, 90)
    $p1.AddArc($x1 + $w1 - $d1, $y1 + $h1 - $d1, $d1, $d1, 0, 90)
    $p1.AddArc($x1, $y1 + $h1 - $d1, $d1, $d1, 90, 90)
    $p1.CloseFigure()
    $g.FillPath($accent, $p1)

    $p2 = New-Object System.Drawing.Drawing2D.GraphicsPath
    $x2 = [int](84 * $s); $y2 = [int](158 * $s); $w2 = [int](88 * $s); $h2 = [int](56 * $s)
    $p2.AddArc($x2, $y2, $d1, $d1, 180, 90)
    $p2.AddArc($x2 + $w2 - $d1, $y2, $d1, $d1, 270, 90)
    $p2.AddArc($x2 + $w2 - $d1, $y2 + $h2 - $d1, $d1, $d1, 0, 90)
    $p2.AddArc($x2, $y2 + $h2 - $d1, $d1, $d1, 90, 90)
    $p2.CloseFigure()
    $g.FillPath($muted, $p2)

    $g.Dispose()
    return $bmp
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$icoPath = Join-Path $root 'app.ico'

$sizes = @(256, 64, 48, 32, 16)
$pngs = @()
foreach ($sz in $sizes) {
    $bmp = New-IconBitmap $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += ,($ms.ToArray())
    $bmp.Dispose()
    $ms.Dispose()
}

$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($out)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $data = $pngs[$i]
    $bw.Write([Byte]$(if ($sz -ge 256) { 0 } else { $sz }))
    $bw.Write([Byte]$(if ($sz -ge 256) { 0 } else { $sz }))
    $bw.Write([Byte]0)
    $bw.Write([Byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($data in $pngs) { $bw.Write($data) }
$bw.Flush()
[System.IO.File]::WriteAllBytes($icoPath, $out.ToArray())
$bw.Dispose()
Write-Host ("icon written: " + (Get-Item $icoPath).Length + " bytes")
