param(
    [string]$Version = "1.0.0"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

dotnet publish "src\DisplayHub\DisplayHub.csproj" -c Release -o "dist" -v minimal

$zip = Join-Path $root "dist\DisplayHub-$Version-win-x64.zip"
if (Test-Path $zip) {
    Remove-Item $zip -Force
}

Compress-Archive -Path "dist\DisplayHub.exe", "README.md", "LICENSE", "THIRD_PARTY_NOTICES.md", "docs" -DestinationPath $zip -CompressionLevel Optimal
Write-Host "Software package: $zip"

$sourceZip = Join-Path $root "dist\DisplayHub-$Version-source.zip"
if (Test-Path $sourceZip) {
    Remove-Item $sourceZip -Force
}

git archive --format=zip --output="$sourceZip" HEAD
Write-Host "Source package: $sourceZip"
