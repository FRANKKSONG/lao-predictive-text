# Draws the ຄຳນຳ app icon (ink tile, white ກ, brass cursor) at every Windows icon size into one .ico (PNG frames),
# and the ຄຳ|ນຳ wordmark for the Settings window (dark and light), from the design in docs\brand.
# Needs the Saysettha OT font on the PC that builds (the official Lao font); other PCs only get the pictures.
param([string]$Out = "$PSScriptRoot\..\source\app.ico", [string]$Ui = "$PSScriptRoot\..\source\Ui")
Add-Type -AssemblyName System.Drawing

$Ink   = [System.Drawing.Color]::FromArgb(255, 0x1F, 0x1D, 0x19)
$Paper = [System.Drawing.Color]::FromArgb(255, 0xF7, 0xF4, 0xEE)
$Brass = [System.Drawing.Color]::FromArgb(255, 0xB8, 0x9B, 0x5E)   # Option A, Muted Brass (B: Antique Gold #A88446)
$LaoFont = 'Saysettha OT'

function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, 2 * $r, 2 * $r, 180, 90); $p.AddArc($x + $w - 2 * $r, $y, 2 * $r, 2 * $r, 270, 90)
    $p.AddArc($x + $w - 2 * $r, $y + $h - 2 * $r, 2 * $r, 2 * $r, 0, 90); $p.AddArc($x, $y + $h - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $p.CloseFigure(); return $p
}

# Text as a filled path, scaled so its ink box is exactly $h tall with its left edge at $x and centred on $cy.
function GlyphPath([string]$text, [string]$font, [float]$x, [float]$cy, [float]$h) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $fam = New-Object System.Drawing.FontFamily($font)
    $p.AddString($text, $fam, [int][System.Drawing.FontStyle]::Bold, 100, (New-Object System.Drawing.PointF(0, 0)), [System.Drawing.StringFormat]::GenericTypographic)
    $b = $p.GetBounds(); $k = $h / $b.Height
    $m = New-Object System.Drawing.Drawing2D.Matrix
    $m.Translate($x, $cy - $h / 2); $m.Scale($k, $k); $m.Translate(-$b.X, -$b.Y)
    $p.Transform($m); return $p
}

function Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $m = [Math]::Max(0.5, $s * 0.04); $w = $s - 2 * $m
    $tile = RoundRect $m $m $w $w ($w * 0.24)
    $g.FillPath((New-Object System.Drawing.SolidBrush($Ink)), $tile)
    # Small sizes: a bigger letter and a thicker cursor, so both still read at 16 px.
    $small = $s -le 24
    $gh = $s * $(if ($small) { 0.56 } else { 0.42 })
    $gx = $s * $(if ($small) { 0.16 } else { 0.22 })
    $glyph = GlyphPath ([string][char]0x0E81) $LaoFont $gx ($s * 0.5) $gh
    $g.FillPath([System.Drawing.Brushes]::White, $glyph)
    $gb = $glyph.GetBounds()
    $bw = [Math]::Max(1.0, $s * $(if ($small) { 0.09 } else { 0.055 }))
    $bx = $gb.Right + $s * $(if ($small) { 0.07 } else { 0.08 })
    $bh = $s * $(if ($small) { 0.66 } else { 0.50 })
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($Brass)), [float]$bx, [float]($s * 0.5 - $bh / 2), [float]$bw, [float]$bh)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$frames = @(); foreach ($s in $sizes) { $frames += , (Frame $s) }
$fs = [System.IO.File]::Create($Out); $bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $frames[$i].Length
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$len); $bw.Write([UInt32]$offset); $offset += $len
}
foreach ($f in $frames) { $bw.Write($f) }
$bw.Close()

# Wordmark ຄຳ|ນຳ (letters in ink or paper, the cursor in brass), 3x for sharp scaling.
function Wordmark([System.Drawing.Color]$letters, [string]$file) {
    $H = 180; $W = 560
    $bmp = New-Object System.Drawing.Bitmap($W, $H)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $brush = New-Object System.Drawing.SolidBrush($letters)
    $left = GlyphPath ([string][char]0x0E84 + [char]0x0EB3) $LaoFont 6 ($H * 0.5) ($H * 0.86)
    $g.FillPath($brush, $left)
    $lb = $left.GetBounds()
    $bx = $lb.Right + $H * 0.10; $bwid = $H * 0.06
    # The cursor is centred on the letters' bodies (ຄ without the ◌ໍ above), not on the whole ink box.
    $fam = New-Object System.Drawing.FontFamily($LaoFont)
    $full = New-Object System.Drawing.Drawing2D.GraphicsPath
    $full.AddString(([string][char]0x0E84 + [char]0x0EB3), $fam, [int][System.Drawing.FontStyle]::Bold, 100, (New-Object System.Drawing.PointF(0, 0)), [System.Drawing.StringFormat]::GenericTypographic)
    $body = New-Object System.Drawing.Drawing2D.GraphicsPath
    $body.AddString(([string][char]0x0E84), $fam, [int][System.Drawing.FontStyle]::Bold, 100, (New-Object System.Drawing.PointF(0, 0)), [System.Drawing.StringFormat]::GenericTypographic)
    $fb = $full.GetBounds(); $bb = $body.GetBounds(); $k = ($H * 0.86) / $fb.Height
    $mid = $H * 0.5 - $H * 0.86 / 2 + (($bb.Top + $bb.Bottom) / 2 - $fb.Top) * $k
    $bh = $bb.Height * $k * 1.15
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($Brass)), [float]$bx, [float]($mid - $bh / 2), [float]$bwid, [float]$bh)
    $right = GlyphPath ([string][char]0x0E99 + [char]0x0EB3) $LaoFont ($bx + $bwid + $H * 0.10) ($H * 0.5) ($H * 0.86)
    $g.FillPath($brush, $right)
    $rb = $right.GetBounds()
    $g.Dispose()
    $crop = $bmp.Clone((New-Object System.Drawing.Rectangle(0, 0, [int][Math]::Ceiling($rb.Right + 8), $H)), $bmp.PixelFormat)
    $crop.Save($file, [System.Drawing.Imaging.ImageFormat]::Png); $crop.Dispose(); $bmp.Dispose()
}
Wordmark $Ink (Join-Path $Ui 'wordmark-light.png')
Wordmark $Paper (Join-Path $Ui 'wordmark-dark.png')
"icon + wordmarks written"
