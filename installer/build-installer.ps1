# Gera o instalador: dist\RobinBugBrowser-Setup.exe (um arquivo só, não precisa de .NET instalado)
#   powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
# Inclui: navegador publicado (self-contained win-x64) + yt-dlp.exe (se encontrado).
# O FFmpeg (231 MB) não vai junto: o instalador oferece instalá-lo pelo winget.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:PATH = "C:\Program Files\dotnet;$env:PATH"
$art = Join-Path $root 'artifacts'
$app = Join-Path $art 'app'
$zip = Join-Path $art 'payload.zip'
$dist = Join-Path $root 'dist'

if (Test-Path $art) { Remove-Item $art -Recurse -Force }
New-Item -ItemType Directory -Force $app, $dist | Out-Null

Write-Output '1/4 Publicando o navegador (self-contained)...'
dotnet publish (Join-Path $root 'src\RobinBug.Browser\RobinBug.Browser.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishReadyToRun=true -p:DebugType=none -o $app --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Falha ao publicar o navegador' }
Remove-Item (Join-Path $app 'TestPages') -Recurse -Force -ErrorAction SilentlyContinue

Write-Output '2/4 Copiando o yt-dlp...'
$yt = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\yt-dlp.yt-dlp_*" -Recurse -Filter yt-dlp.exe -ErrorAction SilentlyContinue | Select-Object -First 1
if ($yt) { Copy-Item $yt.FullName $app } else { Write-Warning 'yt-dlp.exe não encontrado: o instalador sairá sem ele (winget install yt-dlp.yt-dlp)' }

Write-Output '3/4 Compactando o pacote...'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($app, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)

Write-Output '4/4 Gerando o instalador...'
dotnet publish (Join-Path $root 'src\RobinBug.Installer\RobinBug.Installer.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o (Join-Path $art 'setup') --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Falha ao gerar o instalador' }
Copy-Item (Join-Path $art 'setup\RobinBugBrowser-Setup.exe') $dist -Force
$size = [math]::Round((Get-Item (Join-Path $dist 'RobinBugBrowser-Setup.exe')).Length / 1MB, 1)
Write-Output "Pronto: dist\RobinBugBrowser-Setup.exe ($size MB)"
