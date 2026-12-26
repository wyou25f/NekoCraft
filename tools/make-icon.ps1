Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root "src\NekoCraft.Launcher\Assets"
New-Item -ItemType Directory -Force -Path $assets | Out-Null
$iconPath = Join-Path $assets "neko.ico"

function Draw-NekoIcon([int]$size) {
    $scale = $size / 256.0
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    function Pt([double]$x, [double]$y) {
        return [System.Drawing.PointF]::new([single]($x * $scale), [single]($y * $scale))
    }

    function Rect([double]$x, [double]$y, [double]$w, [double]$h) {
        return [System.Drawing.RectangleF]::new(
            [single]($x * $scale), [single]($y * $scale),
            [single]($w * $scale), [single]($h * $scale))
    }

    $fur = [System.Drawing.Color]::FromArgb(255, 251, 248, 242)
    $ink = [System.Drawing.Color]::FromArgb(255, 27, 31, 42)
    $pink = [System.Drawing.Color]::FromArgb(255, 255, 185, 198)
    $blush = [System.Drawing.Color]::FromArgb(190, 255, 159, 176)
    $red = [System.Drawing.Color]::FromArgb(255, 239, 69, 87)
    $redLight = [System.Drawing.Color]::FromArgb(255, 255, 140, 155)
    $gold = [System.Drawing.Color]::FromArgb(255, 255, 211, 125)
    $goldDeep = [System.Drawing.Color]::FromArgb(255, 154, 106, 34)

    $furBrush = New-Object System.Drawing.SolidBrush($fur)
    $inkBrush = New-Object System.Drawing.SolidBrush($ink)
    $pinkBrush = New-Object System.Drawing.SolidBrush($pink)
    $blushBrush = New-Object System.Drawing.SolidBrush($blush)
    $redBrush = New-Object System.Drawing.SolidBrush($red)
    $redLightPen = New-Object System.Drawing.Pen($redLight, [single][Math]::Max(1, 2.4 * $scale))
    $goldBrush = New-Object System.Drawing.SolidBrush($gold)
    $goldDeepBrush = New-Object System.Drawing.SolidBrush($goldDeep)
    $whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)

    $headPen = New-Object System.Drawing.Pen($ink, [single][Math]::Max(1.15, 9 * $scale))
    $detailPen = New-Object System.Drawing.Pen($ink, [single][Math]::Max(1, 3.4 * $scale))
    $whiskerPen = New-Object System.Drawing.Pen($ink, [single][Math]::Max(0.9, 2.8 * $scale))
    $whiskerPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $whiskerPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $headPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $detailPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $detailPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

    # уши
    $leftEar = @((Pt 52 104), (Pt 24 18), (Pt 122 58))
    $rightEar = @((Pt 204 104), (Pt 232 18), (Pt 134 58))
    $g.FillPolygon($furBrush, $leftEar)
    $g.DrawPolygon($headPen, $leftEar)
    $g.FillPolygon($furBrush, $rightEar)
    $g.DrawPolygon($headPen, $rightEar)

    # внутренняя часть ушей
    $g.FillPolygon($pinkBrush, @((Pt 60 88), (Pt 44 42), (Pt 106 64)))
    $g.FillPolygon($pinkBrush, @((Pt 196 88), (Pt 212 42), (Pt 150 64)))

    # голова
    $g.FillEllipse($furBrush, (Rect 28 42 200 174))
    $g.DrawEllipse($headPen, (Rect 28 42 200 174))

    # глаза
    $g.FillEllipse($inkBrush, (Rect 82 104 30 42))
    $g.FillEllipse($inkBrush, (Rect 144 104 30 42))
    if ($size -ge 24) {
        $g.FillEllipse($whiteBrush, (Rect 89 109 8 9))
        $g.FillEllipse($whiteBrush, (Rect 151 109 8 9))
        $g.FillEllipse($whiteBrush, (Rect 100 120 4 5))
        $g.FillEllipse($whiteBrush, (Rect 162 120 4 5))
    }

    # румянец
    $g.FillEllipse($blushBrush, (Rect 48 146 38 16))
    $g.FillEllipse($blushBrush, (Rect 170 146 38 16))

    # усики
    if ($size -ge 32) {
        $g.DrawLine($whiskerPen, (Pt 96 142), (Pt 36 130))
        $g.DrawLine($whiskerPen, (Pt 96 152), (Pt 29 152))
        $g.DrawLine($whiskerPen, (Pt 96 162), (Pt 36 176))
        $g.DrawLine($whiskerPen, (Pt 160 142), (Pt 220 130))
        $g.DrawLine($whiskerPen, (Pt 160 152), (Pt 227 152))
        $g.DrawLine($whiskerPen, (Pt 160 162), (Pt 220 176))
    }

    # носик и рот
    $g.FillPolygon($pinkBrush, @((Pt 120 144), (Pt 136 144), (Pt 128 155)))
    $g.DrawPolygon($detailPen, @((Pt 120 144), (Pt 136 144), (Pt 128 155)))
    $g.DrawLine($detailPen, (Pt 128 155), (Pt 128 162))
    $g.DrawArc($detailPen, (Rect 116 154 24 20), 0, 180)

    # ошейник
    $collar = (Rect 72 188 112 27)
    $g.FillRectangle($redBrush, $collar)
    $g.DrawRectangle($headPen, [single]$collar.X, [single]$collar.Y, [single]$collar.Width, [single]$collar.Height)
    if ($size -ge 32) {
        $g.DrawLine($redLightPen, (Pt 82 196), (Pt 174 196))
    }

    # бубенчик
    $g.FillEllipse($goldBrush, (Rect 108 201 40 40))
    $g.DrawEllipse($headPen, (Rect 108 201 40 40))
    if ($size -ge 24) {
        $g.FillEllipse($goldDeepBrush, (Rect 124 224 8 8))
        $g.FillEllipse($whiteBrush, (Rect 116 208 8 7))
    }

    # искорка
    if ($size -ge 32) {
        $g.FillPolygon($redBrush, @((Pt 214 168), (Pt 218 180), (Pt 230 184), (Pt 218 188), (Pt 214 200), (Pt 210 188), (Pt 198 184), (Pt 210 180)))
    }

    $g.Dispose()
    $headPen.Dispose()
    $detailPen.Dispose()
    $whiskerPen.Dispose()
    $redLightPen.Dispose()
    $furBrush.Dispose()
    $inkBrush.Dispose()
    $pinkBrush.Dispose()
    $blushBrush.Dispose()
    $redBrush.Dispose()
    $goldBrush.Dispose()
    $goldDeepBrush.Dispose()
    $whiteBrush.Dispose()
    return $bmp
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = @()
foreach ($size in $sizes) {
    $bmp = Draw-NekoIcon $size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $frames += ,@($size, $ms.ToArray())
    $ms.Dispose()
    $bmp.Dispose()
}

$out = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($out)
$writer.Write([UInt16]0)
$writer.Write([UInt16]1)
$writer.Write([UInt16]$frames.Count)

$offset = 6 + 16 * $frames.Count
foreach ($frame in $frames) {
    $size = [int]$frame[0]
    $bytes = [byte[]]$frame[1]
    $dim = if ($size -ge 256) { 0 } else { $size }
    $writer.Write([byte]$dim)
    $writer.Write([byte]$dim)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]32)
    $writer.Write([UInt32]$bytes.Length)
    $writer.Write([UInt32]$offset)
    $offset += $bytes.Length
}

foreach ($frame in $frames) {
    $writer.Write([byte[]]$frame[1])
}

$writer.Flush()
[System.IO.File]::WriteAllBytes($iconPath, $out.ToArray())
$writer.Dispose()
$out.Dispose()

Write-Host "Icon written to $iconPath ($([Math]::Round((Get-Item $iconPath).Length / 1024, 1)) KB)"
