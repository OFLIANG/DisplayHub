param(
    [string]$Version = "0.2.0"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

dotnet publish "src\DisplayHub\DisplayHub.csproj" -c Release -o "dist" -v minimal

$zip = Join-Path $root "dist\DisplayHub-$Version-win-x64.zip"
if (Test-Path $zip) {
    Remove-Item $zip -Force
}

Compress-Archive -Path "dist\DisplayHub.exe", "README.md" -DestinationPath $zip -CompressionLevel Optimal
Write-Host "Package: $zip"
