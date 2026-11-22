# src/app.ico を生成する(各サイズを個別に描画して PNG 形式で ICO に格納)
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/make-icon.ps1
# デザイン: 青緑 → 青のグラデーション角丸に、白い「配信中」マーク ((•))
Add-Type -AssemblyName System.Drawing

$out = Join-Path $PSScriptRoot '..\src\app.ico'
$preview = Join-Path $PSScriptRoot 'icon-preview.png'
$sizes = 16, 24, 32, 48, 64, 128, 256

function New-RoundedRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Draw-Icon([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    $m = [Math]::Max(0.5, $s * 0.03)
    $rect = New-RoundedRect $m $m ($s - 2 * $m) ($s - 2 * $m) ($s * 0.22)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, 0)), (New-Object System.Drawing.PointF($s, $s)),
        [System.Drawing.Color]::FromArgb(255, 20, 184, 166), [System.Drawing.Color]::FromArgb(255, 37, 99, 235))
    $g.FillPath($brush, $rect)

    $c = $s / 2.0
    $white = [System.Drawing.Brushes]::White
    # 中心の点
    $dot = $s * 0.13
    $g.FillEllipse($white, [single]($c - $dot), [single]($c - $dot), [single]($dot * 2), [single]($dot * 2))
    # 左右の電波(小さいサイズは 1 本、大きいサイズは 2 本)
    $radii = if ($s -ge 32) { @(0.24, 0.36) } else { @(0.30) }
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, [single]([Math]::Max(1.5, $s * 0.065)))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    foreach ($rr in $radii) {
        $r = $s * $rr
        $box = New-Object System.Drawing.RectangleF([single]($c - $r), [single]($c - $r), [single]($r * 2), [single]($r * 2))
        $g.DrawArc($pen, $box, 140, 80)   # 左
        $g.DrawArc($pen, $box, -40, 80)   # 右
    }
    $pen.Dispose(); $g.Dispose(); $brush.Dispose(); $rect.Dispose()
    return $bmp
}

# 256px は PNG、それ未満は従来の DIB(32bit BGRA + AND マスク)で格納する
# (小さいサイズを PNG にすると、.NET などで正しく読めないことがあるため)
function To-Dib($bmp) {
    $s = $bmp.Width
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    $maskRow = [int]([Math]::Ceiling($s / 32.0) * 4)
    $bw.Write([UInt32]40); $bw.Write([Int32]$s); $bw.Write([Int32]($s * 2))
    $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]0)
    $bw.Write([UInt32]($s * $s * 4 + $maskRow * $s)); $bw.Write([Int32]0); $bw.Write([Int32]0); $bw.Write([UInt32]0); $bw.Write([UInt32]0)
    $rect = New-Object System.Drawing.Rectangle(0, 0, $s, $s)
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $raw = New-Object byte[] ($data.Stride * $s)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $raw, 0, $raw.Length)
    $bmp.UnlockBits($data)
    for ($y = $s - 1; $y -ge 0; $y--) { $bw.Write($raw, $y * $data.Stride, $s * 4) } # 下の行から
    $bw.Write((New-Object byte[] ($maskRow * $s)))                                   # AND マスク(アルファを使うので全部 0)
    $bw.Flush()
    return , $ms.ToArray()
}

$pngs = foreach ($s in $sizes) {
    $bmp = Draw-Icon $s
    if ($s -eq 256) {
        $bmp.Save($preview, [System.Drawing.Imaging.ImageFormat]::Png)
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bytes = $ms.ToArray()
    } else {
        $bytes = To-Dib $bmp
    }
    $bmp.Dispose()
    , $bytes
}

# ICO 形式: ヘッダ(6) + エントリ(16 x n) + PNG データ
$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter($fs)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Dispose()
"wrote $out"
