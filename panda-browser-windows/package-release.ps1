# Publishes PandaBrowser + CapCut-style PandaBrowserSetup.exe into a Cloudflare-ready ZIP
param(
    [string]$Version = "2.02.00",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET 8 SDK not found. Install it from https://dotnet.microsoft.com/download/dotnet/8.0"
}

$OutDir = Join-Path $PSScriptRoot "dist"
$AppDir = Join-Path $OutDir "app"
$ZipPath = Join-Path $PSScriptRoot "panda-browser-windows-v$Version.zip"

if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
New-Item -ItemType Directory -Path $AppDir | Out-Null

Write-Host "1/3 Publishing PandaBrowser ($Runtime)..."
dotnet publish "$PSScriptRoot\src\PandaBrowser\PandaBrowser.csproj" `
    -c Release -r $Runtime --self-contained false -o $AppDir

Write-Host "2/3 Publishing PandaBrowserSetup.exe ($Runtime)..."
dotnet publish "$PSScriptRoot\src\PandaBrowser.Installer\PandaBrowser.Installer.csproj" `
    -c Release -r $Runtime --self-contained false -p:PublishSingleFile=true -o $OutDir

Write-Host "3/3 Creating release archive..."
Compress-Archive -Path "$OutDir\*" -DestinationPath $ZipPath -CompressionLevel Optimal

$SizeMB = [math]::Round((Get-Item $ZipPath).Length / 1MB, 2)
$Hash = (Get-FileHash -Path $ZipPath -Algorithm SHA256).Hash

Write-Host ""
Write-Host "Ready to upload to Cloudflare R2 or Pages:"
Write-Host "  ZIP:    $ZipPath"
Write-Host "  Size:   $SizeMB MB ZIP"
Write-Host "  SHA256: $Hash"
Write-Host ""
Write-Host "Next: paste the public ZIP URL, Size, and SHA256 into CONFIG inside installer-web/index.html"
