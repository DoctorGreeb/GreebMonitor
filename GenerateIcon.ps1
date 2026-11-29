Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap 256, 256, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::FromArgb(16, 24, 20))
$halo = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(35, 83, 220, 110))
$g.FillEllipse($halo, 12, 12, 232, 232)

$stemPath = New-Object System.Drawing.Drawing2D.GraphicsPath
$stemPath.AddBezier(105, 132, 101, 160, 92, 192, 100, 215)
$stemPath.AddBezier(100, 215, 130, 229, 164, 222, 169, 210)
$stemPath.AddBezier(169, 210, 165, 181, 154, 153, 158, 132)
$stemPath.CloseFigure()
$stemBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.Rectangle]::new(90,130,85,100)), ([System.Drawing.Color]::FromArgb(255,255,245,210)), ([System.Drawing.Color]::FromArgb(255,202,178,132)), 0
$g.FillPath($stemBrush, $stemPath)

$cap = New-Object System.Drawing.Drawing2D.GraphicsPath
$cap.AddBezier(28, 137, 39, 68, 87, 35, 132, 35)
$cap.AddBezier(132, 35, 185, 35, 222, 72, 230, 137)
$cap.AddBezier(230, 137, 184, 164, 76, 165, 28, 137)
$cap.CloseFigure()
$capBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.Rectangle]::new(28,35,202,130)), ([System.Drawing.Color]::FromArgb(255,255,111,55)), ([System.Drawing.Color]::FromArgb(255,150,30,26)), 90
$g.FillPath($capBrush, $cap)
$outline = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255,255,190,115), 5)
$g.DrawPath($outline, $cap)

$spotBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255,255,245,220))
foreach ($spot in @(@(78,78,20,15), @(122,56,22,17), @(174,78,22,16), @(54,112,17,13), @(202,112,15,12), @(120,105,24,17), @(166,126,14,10))) {
    $g.FillEllipse($spotBrush, $spot[0], $spot[1], $spot[2], $spot[3])
}
$grass = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255,100,230,125), 6)
$g.DrawArc($grass, 39, 191, 178, 52, 190, 160)
$leaf = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255,68,190,91))
$g.FillEllipse($leaf, 36, 190, 29, 13)
$g.FillEllipse($leaf, 191, 190, 29, 13)

$hIcon = $bmp.GetHicon()
$icon = [System.Drawing.Icon]::FromHandle($hIcon)
$stream = [System.IO.File]::Open("mushroom.ico", [System.IO.FileMode]::Create)
try { $icon.Save($stream) } finally { $stream.Dispose(); $icon.Dispose(); $g.Dispose(); $bmp.Dispose() }
