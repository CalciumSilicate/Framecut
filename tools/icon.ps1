$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
$converter = [Windows.Media.BrushConverter]::new()
$glyph = [Windows.Media.Geometry]::Parse("M0,23 L8,1 Q8.5,0 10,0 L29,0 L26,7 L13,7 L7,23Z M11,23 L15.5,11 L24.5,11 L22,17 L18.5,17 L16,23Z")
$sizes = @(16,24,32,48,64,128,256)
$stream = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($stream)
$writer.Write([int16]0)
$writer.Write([int16]1)
$writer.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($size in $sizes) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $draw = $visual.RenderOpen()
    $draw.PushTransform([Windows.Media.ScaleTransform]::new($size/40.0,$size/40.0))
    $draw.DrawRoundedRectangle($converter.ConvertFromString("#15181E"),$null,[Windows.Rect]::new(0,0,40,40),9,9)
    $draw.PushTransform([Windows.Media.TranslateTransform]::new(5,8.5))
    $draw.DrawGeometry($converter.ConvertFromString("#6DEAC6"),$null,$glyph)
    $draw.Close()
    $img = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $img.Render($visual)
    $enc = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($img))
    $png = [IO.MemoryStream]::new()
    $enc.Save($png)
    $writer.Write([byte]($size%256))
    $writer.Write([byte]($size%256))
    $writer.Write([int16]0)
    $writer.Write([int16]1)
    $writer.Write([int16]32)
    $writer.Write([int]$png.Length)
    $writer.Write([int]$offset)
    $pos=$stream.Position
    $stream.Position=$offset
    $writer.Write($png.ToArray())
    $offset+=$png.Length
    $stream.Position=$pos
}
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot '../Framecut.ico'),$stream.ToArray())
$writer.Dispose()
