# Build the Windows icon directly from the paths of the settings logo.
# Run in Windows PowerShell 5.1. No external services or raster source files.
[CmdletBinding()]
param([string]$Output = '')
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$Output) { $Output = Join-Path $PSScriptRoot '..\src\Desktop\ATF.ico' }
Add-Type -AssemblyName PresentationCore,WindowsBase
[xml]$svg = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\ui\assets\atf.svg'))
$mark = $svg.svg.g
[double[]]$box = $svg.svg.viewBox -split ' '
$ratio = [double]$svg.svg.width / [double]$svg.svg.height
$matrix = [Windows.Media.Matrix]::Parse($mark.transform.Substring(7).TrimEnd(')'))
$fill = [Windows.Media.BrushConverter]::new().ConvertFromInvariantString($mark.fill)
$outline = [Windows.Media.BrushConverter]::new().ConvertFromInvariantString($mark.stroke)
$glyphs = foreach ($path in $mark.path) { [Windows.Media.Geometry]::Parse($path.d) }
# Include the caption's exact pixel size at common Windows display scales.
$captionSizes = foreach ($dpi in 96,120,144,168,192,216,240,264,288,336,384) {
    [int][Math]::Round([Math]::Round(18*$dpi/96.0)*1.05)
}
$sizes = @((@(16,18,20,22,24,27,32,36,40,45,48,54,64,72,96,128,256) + $captionSizes) | Sort-Object -Unique)
$frames = [Collections.Generic.List[byte[]]]::new()
foreach ($size in $sizes) {
    # Tiny marks need an optical keyline around the white letters. Keep it
    # behind the fill so the counters and strokes retain their proportions.
    $small = $size -lt 64
    $thickness = if ($small) { 2*[Math]::Min(10.0,250.0/$size) } else { [Math]::Max([double]$mark.'stroke-width',286.0/$size) }
    $pen = [Windows.Media.Pen]::new($outline,$thickness)
    $pen.LineJoin = [Windows.Media.PenLineJoin]::Round
    $visual = [Windows.Media.DrawingVisual]::new()
    $dc = $visual.RenderOpen()
    $scale = $size / [Math]::Max($box[2],256.0+$thickness)
    $t = $matrix
    $t.Translate(-($box[0]+$box[2]/2),-($box[1]+$box[3]/2))
    $t.Scale($scale,$scale/$ratio)
    $t.Translate($size/2,$size/2)
    $dc.PushTransform([Windows.Media.MatrixTransform]::new($t))
    foreach ($glyph in $glyphs) { $dc.DrawGeometry($fill,$pen,$glyph) }
    if ($small) { foreach ($glyph in $glyphs) { $dc.DrawGeometry($fill,$null,$glyph) } }
    $dc.Pop()
    $dc.Close()
    $pixels = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $pixels.Render($visual)
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($pixels))
    $buffer = [IO.MemoryStream]::new()
    $png.Save($buffer)
    $frames.Add($buffer.ToArray())
    $buffer.Dispose()
}
$icon = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($icon)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6+16*$sizes.Count
    for ($n=0;$n -lt $sizes.Count;$n++) {
        $side = [byte]($sizes[$n] % 256)
        $writer.Write($side)
        $writer.Write($side)
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frames[$n].Length)
        $writer.Write([uint32]$offset)
        $offset += $frames[$n].Length
    }
    foreach ($frame in $frames) { $writer.Write($frame) }
    $writer.Flush()
    if ($icon.Length -ne $offset) { throw 'Invalid ICO directory' }
    [IO.File]::WriteAllBytes($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output),$icon.ToArray())
} finally { $writer.Dispose(); $icon.Dispose() }
