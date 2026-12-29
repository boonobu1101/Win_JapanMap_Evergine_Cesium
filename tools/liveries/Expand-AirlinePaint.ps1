param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Destination
)

# Use the same WPF decoder and pixel format as the original runtime upload.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore
$stream = [System.IO.File]::OpenRead($Source)
try {
    $decoder = [System.Windows.Media.Imaging.PngBitmapDecoder]::new(
        $stream, [System.Windows.Media.Imaging.BitmapCreateOptions]::IgnoreColorProfile,
        [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
    $image = [System.Windows.Media.Imaging.FormatConvertedBitmap]::new(
        $decoder.Frames[0], [System.Windows.Media.PixelFormats]::Bgra32, $null, 0)
    if ($image.PixelWidth -ne 4096 -or $image.PixelHeight -ne 1536) {
        throw 'Expected a 4096 x 1536 airline paint atlas.'
    }
    $stride = $image.PixelWidth * 4
    $pixels = [byte[]]::new($stride * $image.PixelHeight)
    $image.CopyPixels($pixels, $stride, 0)
    [System.IO.File]::WriteAllBytes($Destination, $pixels)
}
finally {
    $stream.Dispose()
}
