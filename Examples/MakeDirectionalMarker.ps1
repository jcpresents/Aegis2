# Rebuild the simple test sprites; no external texture dependency is required.
Add-Type -AssemblyName System.Drawing
$root = Join-Path $PSScriptRoot '..\Textures\GrowthMass\Proof'
New-Item -ItemType Directory -Force -Path $root | Out-Null
foreach ($direction in @(@('north',0),@('east',90),@('south',180),@('west',270))) {
    $bitmap = New-Object System.Drawing.Bitmap 64,64,([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $graphics.TranslateTransform(32,32)
        $graphics.RotateTransform([single]$direction[1])
        $graphics.TranslateTransform(-32,-32)
        $points = [System.Drawing.Point[]]@(
            (New-Object System.Drawing.Point 32,3), (New-Object System.Drawing.Point 55,35),
            (New-Object System.Drawing.Point 41,35), (New-Object System.Drawing.Point 41,58),
            (New-Object System.Drawing.Point 23,58), (New-Object System.Drawing.Point 23,35),
            (New-Object System.Drawing.Point 9,35))
        $fill = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255,255,40,200))
        $outline = New-Object System.Drawing.Pen ([System.Drawing.Color]::Black), 3
        try { $graphics.FillPolygon($fill,$points); $graphics.DrawPolygon($outline,$points) }
        finally { $fill.Dispose(); $outline.Dispose() }
        $bitmap.Save((Join-Path $root ('GM_StageArrow_' + $direction[0] + '.png')),
            [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
}
