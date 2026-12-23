# Gera os ícones a partir de branding/icon.xaml (WPF, sem dependências):
#   powershell -ExecutionPolicy Bypass -File branding/render-icons.ps1
# Saídas: src/RobinBug.Browser/Assets/app.png + app.ico, branding/png/*, ícones do Android (mipmap).
param([string]$Root = (Split-Path -Parent $PSScriptRoot))
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$ErrorActionPreference = 'Stop'

$xaml = Get-Content -Raw -Encoding UTF8 (Join-Path $Root 'branding\icon.xaml')

function Render-Png([int]$size, [string]$file, [double]$scaleInner = 1.0, [string]$bg = $null, [switch]$Mono) {
    $canvas = [Windows.Markup.XamlReader]::Parse($xaml)
    if ($Mono) {
        foreach ($c in $canvas.Children) {
            if ($c.Fill -and $c.Fill.ToString() -ne '#FF07090F') { $c.Fill = [Windows.Media.Brushes]::White }
            elseif ($c.Fill) { $c.Fill = [Windows.Media.Brushes]::Transparent }
            if ($c.Stroke) { $c.Stroke = [Windows.Media.Brushes]::White }
        }
    }
    $grid = New-Object Windows.Controls.Grid
    $grid.Width = $size; $grid.Height = $size
    if ($bg) { $grid.Background = (New-Object Windows.Media.BrushConverter).ConvertFromString($bg) }
    $vb = New-Object Windows.Controls.Viewbox
    $vb.Child = $canvas
    $inner = $size * $scaleInner
    $vb.Width = $inner; $vb.Height = $inner
    $grid.Children.Add($vb) | Out-Null
    $grid.Measure([Windows.Size]::new($size, $size))
    $grid.Arrange([Windows.Rect]::new(0, 0, $size, $size))
    $grid.UpdateLayout()
    $rtb = New-Object Windows.Media.Imaging.RenderTargetBitmap($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $rtb.Render($grid)
    $enc = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($rtb))
    New-Item -ItemType Directory -Force (Split-Path $file) | Out-Null
    $fs = [IO.File]::Create($file); $enc.Save($fs); $fs.Close()
}

# ---- Windows
$png = Join-Path $Root 'branding\png'
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
foreach ($s in $sizes + 512 + 1024) { Render-Png $s (Join-Path $png "icon-$s.png") }
Copy-Item (Join-Path $png 'icon-256.png') (Join-Path $Root 'src\RobinBug.Browser\Assets\app.png') -Force

# .ico com PNGs embutidos (Windows Vista+)
$ico = Join-Path $Root 'src\RobinBug.Browser\Assets\app.ico'
$datas = foreach ($s in $sizes) { ,[IO.File]::ReadAllBytes((Join-Path $png "icon-$s.png")) }
$ms = New-Object IO.MemoryStream
$bw = New-Object IO.BinaryWriter($ms)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $datas[$i]
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$d.Length); $bw.Write([UInt32]$offset)
    $offset += $d.Length
}
foreach ($d in $datas) { $bw.Write($d) }
$bw.Flush(); [IO.File]::WriteAllBytes($ico, $ms.ToArray())
Copy-Item $ico (Join-Path $Root 'branding\app.ico') -Force

# ---- Android (se o projeto existir)
$res = Join-Path $Root 'android\app\src\main\res'
if (Test-Path (Join-Path $Root 'android')) {
    $dens = @{ 'mdpi' = 1; 'hdpi' = 1.5; 'xhdpi' = 2; 'xxhdpi' = 3; 'xxxhdpi' = 4 }
    foreach ($k in $dens.Keys) {
        $f = $dens[$k]
        Render-Png ([int](48 * $f)) (Join-Path $res "mipmap-$k\ic_launcher.png")
        Render-Png ([int](48 * $f)) (Join-Path $res "mipmap-$k\ic_launcher_round.png") 0.80 '#07090F'
        # ícone adaptativo: frente 108dp com o desenho na zona segura (66dp ≈ 61%)
        Render-Png ([int](108 * $f)) (Join-Path $res "mipmap-$k\ic_launcher_foreground.png") 0.62
        Render-Png ([int](108 * $f)) (Join-Path $res "mipmap-$k\ic_launcher_monochrome.png") 0.62 -Mono
    }
    Render-Png 512 (Join-Path $Root 'android\store\icon-512.png')
}
Write-Output "Ícones gerados."
