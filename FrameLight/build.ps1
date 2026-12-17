param([string]$Zig = 'zig', [string]$OutputDirectory = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
Push-Location -LiteralPath $PSScriptRoot
try {
    & $Zig c++ -std=c++17 -Os -s -Wall -Wextra -o (Join-Path $out 'FrameLightReader.exe') reader/main.cpp -luser32 -lbcrypt
    if ($LASTEXITCODE) {throw 'FrameLightReader build failed'}
    Add-Type -AssemblyName System.Drawing
    $sizes = @(16,20,24,32,40,48,64,128,256)
    $images = [System.Collections.Generic.List[byte[]]]::new()
    foreach ($size in $sizes) {
        $bitmap = [System.Drawing.Bitmap]::new($size, $size)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.SmoothingMode = 'AntiAlias'
        $graphics.ScaleTransform(($size/64.0), ($size/64.0))
        $shape = [System.Drawing.Drawing2D.GraphicsPath]::new()
        $shape.AddArc(2,2,30,30,180,90)
        $shape.AddArc(32,2,30,30,270,90)
        $shape.AddArc(32,32,30,30,0,90)
        $shape.AddArc(2,32,30,30,90,90)
        $shape.CloseFigure()
        $face = [System.Drawing.Drawing2D.LinearGradientBrush]::new([System.Drawing.Rectangle]::new(0,0,64,64), [System.Drawing.Color]::FromArgb(65,68,76), [System.Drawing.Color]::FromArgb(14,15,19), [single]85)
        $graphics.FillPath($face,$shape)
        $sweep = [System.Drawing.Pen]::new([System.Drawing.Color]::White,5.6)
        $sweep.StartCap = 'Round'
        $sweep.EndCap = 'Round'
        $graphics.DrawArc($sweep,12,16,40,40,151,188)
        $sweep.Color = [System.Drawing.Color]::FromArgb(255,170,29)
        $sweep.Width = 5.8
        $graphics.DrawLine($sweep,30,39,42,28)
        $graphics.FillEllipse([System.Drawing.Brushes]::Orange,26,34,10,10)
        $stream = [System.IO.MemoryStream]::new()
        $bitmap.Save($stream,[System.Drawing.Imaging.ImageFormat]::Png)
        $images.Add($stream.ToArray())
        foreach ($obj in @($bitmap,$graphics,$shape,$face,$sweep,$stream)) { $obj.Dispose() }
    }
    $writer = [System.IO.BinaryWriter]::new([System.IO.File]::Create((Join-Path $PSScriptRoot 'FrameLight.ico')))
    try {
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]$images.Count)
        $offset = 6+16*$images.Count
        for ($i=0;$i -lt $images.Count;$i++) {
            $n = $sizes[$i] % 256
            $writer.Write([byte[]]@($n,$n,0,0,1,0,32,0))
            $writer.Write([int]$images[$i].Length)
            $writer.Write([int]$offset)
            $offset += $images[$i].Length
        }
        foreach ($img in $images) { $writer.Write([byte[]]$img) }
    } finally { $writer.Dispose() }
    $app = Join-Path $out 'FrameLight.exe'
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /main:FrameLight.Program /win32icon:FrameLight.ico "/out:$app" *.cs
    if ($LASTEXITCODE) {throw 'FrameLight build failed'}
} finally {
    Pop-Location
}
