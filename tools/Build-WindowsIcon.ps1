# Run from Windows PowerShell in STA mode after changing the vector artwork.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
$assets = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\DualSync.App\Assets'
$art = [Windows.Markup.XamlReader]::Parse((Get-Content -Raw -LiteralPath (Join-Path $assets 'DualSyncMark.xaml')))['DualSyncMark']
$sizes = 16,20,24,32,40,48,64,96,128,256
$directory = [IO.MemoryStream]::new()
$images = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($directory)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    foreach ($size in $sizes) {
        $visual = [Windows.Media.DrawingVisual]::new()
        $context = $visual.RenderOpen()
        $context.DrawImage($art, [Windows.Rect]::new(0,0,$size,$size))
        $context.Close()
        $target = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $target.Render($visual)
        $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($target))
        $stream = [IO.MemoryStream]::new()
        try {
            $encoder.Save($stream)
            $writer.Write([byte]($size % 256))
            $writer.Write([byte]($size % 256))
            $writer.Write([uint16]0)
            $writer.Write([uint16]1)
            $writer.Write([uint16]32)
            $writer.Write([uint32]$stream.Length)
            $writer.Write([uint32](6 + 16 * $sizes.Count + $images.Length))
            $stream.WriteTo($images)
        } finally { $stream.Dispose() }
    }
    $images.WriteTo($directory)
    [IO.File]::WriteAllBytes((Join-Path $assets 'DualSync.ico'), $directory.ToArray())
} finally {
    $writer.Dispose()
    $directory.Dispose()
    $images.Dispose()
}
