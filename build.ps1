$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if (!(Test-Path ../zap.zip)) {
    Invoke-WebRequest https://github.com/Flowseal/zapret-discord-youtube/releases/download/2.0.0/zapret-discord-youtube-2.0.0.zip -OutFile ../zap.zip
}
if ((Get-FileHash ../zap.zip).Hash -ne 'd684dd566ff286a4c4fc5615e06455058859f01e98142e2853468a9509ac3d70') { throw 'Archive mismatch' }
# Rasterize the two letter outlines into a multi-resolution Windows icon.
Add-Type -AssemblyName System.Drawing
$frames = foreach ($size in 16,24,32,48,64,128,256) {
    $bmp = [Drawing.Bitmap]::new($size,$size)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform($size / 256.0,$size / 256.0)
    $tile = [Drawing.Drawing2D.GraphicsPath]::new()
    $tile.AddArc(0,0,108,108,180,90)
    $tile.AddArc(148,0,108,108,270,90)
    $tile.AddArc(148,148,108,108,0,90)
    $tile.AddArc(0,148,108,108,90,90)
    $tile.CloseFigure()
    $black = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(16,16,20))
    $red = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(255,47,68))
    $g.FillPath($black,$tile)
    $r = [Drawing.Drawing2D.GraphicsPath]::new()
    $r.AddLine(32,167,32,35)
    $r.AddLine(32,35,100,35)
    $r.AddBezier(100,35,158,35,163,105,124,118)
    $r.AddLine(124,118,154,167)
    $r.AddLine(154,167,112,167)
    $r.AddLine(112,167,86,124)
    $r.AddLine(86,124,69,124)
    $r.AddLine(69,124,69,167)
    $r.CloseFigure()
    $r.AddLine(69,66,95,66)
    $r.AddBezier(95,66,119,66,119,94,95,94)
    $r.AddLine(95,94,69,94)
    $r.CloseFigure()
    $g.FillPath($red,$r)
    $z = [Drawing.Drawing2D.GraphicsPath]::new()
    $z.AddPolygon([Drawing.Point[]]@(
        [Drawing.Point]::new(115,100),[Drawing.Point]::new(226,100),
        [Drawing.Point]::new(226,127),[Drawing.Point]::new(162,192),
        [Drawing.Point]::new(226,192),[Drawing.Point]::new(226,223),
        [Drawing.Point]::new(111,223),[Drawing.Point]::new(111,196),
        [Drawing.Point]::new(175,131),[Drawing.Point]::new(115,131)))
    $outline = [Drawing.Pen]::new($black,12)
    $outline.LineJoin='Round'
    $g.DrawPath($outline,$z)
    $g.FillPath([Drawing.Brushes]::White,$z)
    $stream = [IO.MemoryStream]::new()
    $bmp.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    [PSCustomObject]@{Size=$size; Data=$stream.ToArray()}
    foreach ($item in $stream,$outline,$z,$r,$black,$red,$tile,$g,$bmp) { $item.Dispose() }
}
$icon = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot '../rz.ico')))
try {
    $icon.Write([uint16]0)
    $icon.Write([uint16]1)
    $icon.Write([uint16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($frame in $frames) {
        $icon.Write([byte]($frame.Size % 256))
        $icon.Write([byte]($frame.Size % 256))
        $icon.Write([uint16]0)
        $icon.Write([uint16]1)
        $icon.Write([uint16]32)
        $icon.Write([int]$frame.Data.Length)
        $icon.Write([int]$offset)
        $offset += $frame.Data.Length
    }
    foreach ($frame in $frames) { $icon.Write([byte[]]$frame.Data) }
} finally { $icon.Dispose() }
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
& "$fx\csc.exe" /codepage:65001 /r:Microsoft.CSharp.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /nologo /target:winexe /platform:x64 /win32icon:../rz.ico /resource:../rz.ico,logo /r:System.ServiceProcess.dll /win32manifest:app.manifest /resource:../zap.zip,zap /resource:ui.xaml,ui /resource:Flowseal-LICENSE.txt,license /r:Microsoft.VisualBasic.dll,System.IO.Compression.FileSystem.dll,System.IO.Compression.dll,System.Web.Extensions.dll /r:"$fx\WPF\PresentationFramework.dll" /r:"$fx\WPF\PresentationCore.dll" /r:"$fx\WPF\WindowsBase.dll" /r:System.Xaml.dll /out:../RazZapret.exe /resource:owner.lua,owner.lua App.cs ExeFilter.cs
if ($LASTEXITCODE) {throw 'Build failed'}
